use std::thread;
use std::time::{Duration, Instant};
use windows::core::GUID;
use windows::Win32::Foundation::PROPERTYKEY;
use windows::Win32::Media::Audio::{
    eRender, IAudioClient, IAudioRenderClient, IMMDevice, IMMDeviceEnumerator, MMDeviceEnumerator,
    AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,
    AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY, DEVICE_STATE_ACTIVE, WAVEFORMATEX,
};
use windows::Win32::System::Com::StructuredStorage::{PropVariantClear, PropVariantToStringAlloc};
use windows::Win32::System::Com::{CoCreateInstance, CoTaskMemFree, CLSCTX_ALL, STGM_READ};

const FRIENDLY_NAME: PROPERTYKEY = PROPERTYKEY {
    fmtid: GUID::from_u128(0xa45c254e_df1c_4efd_8020_67d146a850e0),
    pid: 14,
};

pub struct Output {
    client: IAudioClient,
    render: IAudioRenderClient,
    frames: u32,
}

impl Output {
    /// Enumerate active WASAPI render endpoints in the caller's COM apartment.
    pub fn endpoints() -> Result<Vec<String>, String> {
        unsafe { Ok(enumerate()?.into_iter().map(|(_, name, _)| name).collect()) }
    }

    /// The caller owns the MTA COM apartment and must keep it alive until drop.
    pub fn open(endpoint: &str) -> Result<Self, String> {
        if endpoint.trim().is_empty() {
            return Err("An explicit output device is required".into());
        }
        unsafe {
            let mut matched: Option<IMMDevice> = None;
            for (id, name, device) in enumerate()? {
                if name.eq_ignore_ascii_case(endpoint) || id.eq_ignore_ascii_case(endpoint) {
                    if matched.is_some() {
                        return Err(
                            "The output device name is ambiguous; select its endpoint ID".into(),
                        );
                    }
                    matched = Some(device);
                }
            }
            let device = matched
                .ok_or_else(|| format!("Selected audio output is unavailable: {endpoint}"))?;
            let client: IAudioClient = device
                .Activate(CLSCTX_ALL, None)
                .map_err(|e| format!("Cannot activate selected output: {e}"))?;
            let format = WAVEFORMATEX {
                wFormatTag: 1,
                nChannels: 1,
                nSamplesPerSec: 16000,
                nAvgBytesPerSec: 32000,
                nBlockAlign: 2,
                wBitsPerSample: 16,
                cbSize: 0,
            };
            client
                .Initialize(
                    AUDCLNT_SHAREMODE_SHARED,
                    AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                    2_000_000,
                    0,
                    &format,
                    None,
                )
                .map_err(|e| format!("Cannot initialize 16 kHz audio output: {e}"))?;
            let frames = client.GetBufferSize().map_err(|e| e.to_string())?;
            let render: IAudioRenderClient = client.GetService().map_err(|e| e.to_string())?;
            client
                .Start()
                .map_err(|e| format!("Cannot start selected output: {e}"))?;
            Ok(Self {
                client,
                render,
                frames,
            })
        }
    }

    pub fn write(&mut self, samples: &[i16]) -> Result<(), String> {
        let mut offset = 0;
        let mut last_progress = Instant::now();
        while offset < samples.len() {
            unsafe {
                let padding = self.client.GetCurrentPadding().map_err(|e| e.to_string())?;
                let available = self.frames.saturating_sub(padding) as usize;
                if available == 0 {
                    if last_progress.elapsed() > Duration::from_secs(2) {
                        return Err("Selected output stopped accepting audio".into());
                    }
                    thread::sleep(Duration::from_millis(3));
                    continue;
                }
                let count = available.min(samples.len() - offset);
                let dest = self
                    .render
                    .GetBuffer(count as u32)
                    .map_err(|e| e.to_string())?;
                std::ptr::copy_nonoverlapping(
                    samples.as_ptr().add(offset).cast::<u8>(),
                    dest,
                    count * 2,
                );
                self.render
                    .ReleaseBuffer(count as u32, 0)
                    .map_err(|e| e.to_string())?;
                offset += count;
                last_progress = Instant::now();
            }
        }
        Ok(())
    }
}

unsafe fn enumerate() -> Result<Vec<(String, String, IMMDevice)>, String> {
    let enumerator: IMMDeviceEnumerator =
        CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL)
            .map_err(|e| format!("Cannot enumerate audio devices: {e}"))?;
    let devices = enumerator
        .EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE)
        .map_err(|e| format!("Cannot enumerate active output devices: {e}"))?;
    let mut result = Vec::new();
    for i in 0..devices.GetCount().map_err(|e| e.to_string())? {
        let device = devices.Item(i).map_err(|e| e.to_string())?;
        let id_ptr = device.GetId().map_err(|e| e.to_string())?;
        let id = id_ptr.to_string().map_err(|e| e.to_string());
        CoTaskMemFree(Some(id_ptr.0.cast()));
        let id = id?;
        let store = device
            .OpenPropertyStore(STGM_READ)
            .map_err(|e| e.to_string())?;
        let mut value = store.GetValue(&FRIENDLY_NAME).map_err(|e| e.to_string())?;
        let name_ptr = match PropVariantToStringAlloc(&value) {
            Ok(name) => name,
            Err(e) => {
                let _ = PropVariantClear(&mut value);
                return Err(e.to_string());
            }
        };
        let name = name_ptr.to_string().map_err(|e| e.to_string());
        CoTaskMemFree(Some(name_ptr.0.cast()));
        PropVariantClear(&mut value).map_err(|e| e.to_string())?;
        result.push((id, name?, device));
    }
    Ok(result)
}

impl Drop for Output {
    fn drop(&mut self) {
        // Let queued tail samples play before releasing the WASAPI stream.
        let deadline = Instant::now() + Duration::from_secs(1);
        unsafe {
            while Instant::now() < deadline {
                match self.client.GetCurrentPadding() {
                    Ok(0) | Err(_) => break,
                    Ok(_) => thread::sleep(Duration::from_millis(5)),
                }
            }
            let _ = self.client.Stop();
        }
    }
}
