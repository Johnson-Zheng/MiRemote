use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc::{self, Sender},
        Arc,
    },
    thread,
    time::{Duration, Instant},
};
use windows::{
    core::{RuntimeType, GUID},
    Devices::{
        Bluetooth::{
            BluetoothCacheMode, BluetoothConnectionStatus, BluetoothLEDevice,
            GenericAttributeProfile::{
                GattCharacteristic, GattClientCharacteristicConfigurationDescriptorValue as Cccd,
                GattCommunicationStatus, GattDeviceService, GattValueChangedEventArgs,
            },
        },
        Enumeration::DeviceInformation,
    },
    Foundation::TypedEventHandler,
    Storage::Streams::{DataReader, DataWriter},
};
use windows_future::{AsyncStatus, IAsyncOperation};

const SERVICE: GUID = GUID::from_u128(0xab5e00015a214f05bc7daf01f617b664);
const TX: GUID = GUID::from_u128(0xab5e00025a214f05bc7daf01f617b664);
const AUDIO: GUID = GUID::from_u128(0xab5e00035a214f05bc7daf01f617b664);
const CONTROL: GUID = GUID::from_u128(0xab5e00045a214f05bc7daf01f617b664);
const CAPS: &[u8] = &[0x0a, 0x01, 0x00, 0x00, 0x03, 0x03];

#[derive(Debug)]
pub enum Event {
    Connected(String),
    Start(usize),
    Sync(i16, u8),
    Data(Vec<u8>),
    Stop,
    Disconnected(String),
}

enum Incoming {
    Control(Vec<u8>),
    Audio(Vec<u8>),
    Disconnected,
}
fn err(e: impl std::fmt::Display) -> String {
    e.to_string()
}
fn wait<T: RuntimeType + 'static>(
    op: IAsyncOperation<T>,
    stop: &AtomicBool,
    label: &str,
) -> Result<T, String> {
    let until = Instant::now()
        + Duration::from_secs(match label {
            "unsubscribe" | "write" => 2,
            _ => 20,
        });
    loop {
        if stop.load(Ordering::Relaxed) || Instant::now() >= until {
            let _ = op.Cancel();
            return Err(format!("{label}: stopped or timed out"));
        }
        match op.Status().map_err(err)? {
            AsyncStatus::Started => thread::sleep(Duration::from_millis(25)),
            AsyncStatus::Completed => return op.GetResults().map_err(err),
            _ => return op.GetResults().map_err(err),
        }
    }
}
fn select(stop: &AtomicBool) -> Result<Vec<(String, windows::core::HSTRING)>, String> {
    let selector = BluetoothLEDevice::GetDeviceSelectorFromPairingState(true).map_err(err)?;
    let devices = wait(
        DeviceInformation::FindAllAsyncAqsFilter(&selector).map_err(err)?,
        stop,
        "BLE discovery",
    )?;
    let mut out = Vec::new();
    for i in 0..devices.Size().map_err(err)? {
        let d = devices.GetAt(i).map_err(err)?;
        let name = d.Name().map_err(err)?.to_string();
        if [
            "mi rc",
            "xiaomi bluetooth remote 2 pro",
            "小米蓝牙语音遥控器",
        ]
        .contains(&name.trim().to_lowercase().as_str())
        {
            out.push((name, d.Id().map_err(err)?));
        }
    }
    Ok(out)
}
fn characteristic(
    service: &GattDeviceService,
    uuid: GUID,
    stop: &AtomicBool,
) -> Result<GattCharacteristic, String> {
    let result = wait(
        service
            .GetCharacteristicsWithCacheModeAsync(BluetoothCacheMode::Uncached)
            .map_err(err)?,
        stop,
        "characteristics",
    )?;
    if result.Status().map_err(err)? != GattCommunicationStatus::Success {
        return Err("GATT characteristics unavailable".into());
    }
    let all = result.Characteristics().map_err(err)?;
    for i in 0..all.Size().map_err(err)? {
        let c = all.GetAt(i).map_err(err)?;
        if c.Uuid().map_err(err)? == uuid {
            return Ok(c);
        }
    }
    Err(format!("missing ATVV characteristic {uuid:?}"))
}
fn write(tx: &GattCharacteristic, bytes: &[u8], stop: &AtomicBool) -> Result<(), String> {
    let w = DataWriter::new().map_err(err)?;
    w.WriteBytes(bytes).map_err(err)?;
    let result = wait(
        tx.WriteValueWithResultAsync(&w.DetachBuffer().map_err(err)?)
            .map_err(err)?,
        stop,
        "write",
    )?;
    if result.Status().map_err(err)? == GattCommunicationStatus::Success {
        Ok(())
    } else {
        Err("ATVV GATT write failed".into())
    }
}
fn subscribe(
    c: &GattCharacteristic,
    channel: Sender<Incoming>,
    audio: bool,
    stop: &AtomicBool,
) -> Result<i64, String> {
    let token = c
        .ValueChanged(&TypedEventHandler::<
            GattCharacteristic,
            GattValueChangedEventArgs,
        >::new(move |_, args| {
            if let Some(args) = &*args {
                if let Ok(buf) = args.CharacteristicValue() {
                    if let Ok(reader) = DataReader::FromBuffer(&buf) {
                        if let Ok(len) = buf.Length() {
                            let mut bytes = vec![0; len as usize];
                            if reader.ReadBytes(&mut bytes).is_ok() {
                                let _ = channel.send(if audio {
                                    Incoming::Audio(bytes)
                                } else {
                                    Incoming::Control(bytes)
                                });
                            }
                        }
                    }
                }
            }
            Ok(())
        }))
        .map_err(err)?;
    match wait(
        c.WriteClientCharacteristicConfigurationDescriptorAsync(Cccd::Notify)
            .map_err(err)?,
        stop,
        "subscribe",
    ) {
        Ok(GattCommunicationStatus::Success) => Ok(token),
        Ok(_) => {
            let _ = c.RemoveValueChanged(token);
            Err("GATT notification subscribe failed".into())
        }
        Err(e) => {
            let _ = c.RemoveValueChanged(token);
            Err(e)
        }
    }
}
#[derive(Default)]
struct Protocol {
    version: u16,
    frame: usize,
    session: u8,
    active: bool,
    caps: bool,
}
impl Protocol {
    fn control(&mut self, b: &[u8]) -> Result<(Option<Event>, Option<Vec<u8>>), String> {
        match b.first().copied() {
            Some(0x0b) if b.len() >= 7 => {
                self.version = u16::from_be_bytes([b[1], b[2]]);
                let codecs = if self.version >= 0x100 {
                    if b[3] == 0 && b.len() >= 9 && b[4] & 3 != 0 {
                        b[4]
                    } else {
                        b[3]
                    }
                } else if b.len() >= 9 {
                    b[4]
                } else {
                    return Err("malformed ATVV capabilities".into());
                };
                if codecs & 2 == 0 {
                    return Err("remote did not offer 16 kHz codec".into());
                }
                self.frame = u16::from_be_bytes([b[5], b[6]]) as usize;
                if self.frame == 0 {
                    self.frame = 120
                };
                self.caps = true;
                Ok((None, None))
            }
            Some(0x08) if !self.active => Ok((
                None,
                Some(if self.version >= 0x100 {
                    vec![0x0c, 0]
                } else {
                    vec![0x0c, 0, 0]
                }),
            )),
            Some(0x04) => {
                if self.frame == 0 {
                    self.frame = 120;
                }
                self.active = true;
                self.session = b.get(3).copied().unwrap_or(0);
                Ok((Some(Event::Start(self.frame)), None))
            }
            Some(0x00) => {
                self.active = false;
                Ok((Some(Event::Stop), None))
            }
            Some(0x0a) if b.len() >= 7 && self.active => Ok((
                Some(Event::Sync(i16::from_be_bytes([b[4], b[5]]), b[6])),
                None,
            )),
            Some(0x0b) => Err("malformed ATVV capabilities".into()),
            _ => Ok((None, None)),
        }
    }
    fn close_cmd(&self) -> Vec<u8> {
        if self.version >= 0x100 {
            vec![0x0d, self.session]
        } else {
            vec![0x0d]
        }
    }
}

pub fn run(tx: Sender<Event>, stop: Arc<AtomicBool>) -> Result<(), String> {
    if stop.load(Ordering::Relaxed) {
        return Ok(());
    }
    let candidates = select(&stop)?;
    if candidates.len() != 1 {
        return Err(format!(
            "expected one paired RC003, found {}",
            candidates.len()
        ));
    }
    let (name, id) = &candidates[0];
    let device = wait(
        BluetoothLEDevice::FromIdAsync(id).map_err(err)?,
        &stop,
        "open BLE device",
    )?;
    let (send, recv) = mpsc::channel();
    let dis = send.clone();
    let dev_token = device
        .ConnectionStatusChanged(&TypedEventHandler::<
            BluetoothLEDevice,
            windows::core::IInspectable,
        >::new(move |sender, _| {
            if let Some(d) = &*sender {
                if d.ConnectionStatus().ok() == Some(BluetoothConnectionStatus::Disconnected) {
                    let _ = dis.send(Incoming::Disconnected);
                }
            }
            Ok(())
        }))
        .map_err(err)?;
    let result = (|| -> Result<(), String> {
        let services = wait(
            device
                .GetGattServicesForUuidWithCacheModeAsync(SERVICE, BluetoothCacheMode::Uncached)
                .map_err(err)?,
            &stop,
            "ATVV service",
        )?;
        if services.Status().map_err(err)? != GattCommunicationStatus::Success {
            return Err("ATVV service unavailable".into());
        }
        let list = services.Services().map_err(err)?;
        if list.Size().map_err(err)? != 1 {
            return Err("ATVV service not found or ambiguous".into());
        }
        let service = list.GetAt(0).map_err(err)?;
        let inner = (|| -> Result<(), String> {
            let write_char = characteristic(&service, TX, &stop)?;
            let audio = characteristic(&service, AUDIO, &stop)?;
            let control = characteristic(&service, CONTROL, &stop)?;
            let at = subscribe(&audio, send.clone(), true, &stop)?;
            let ct = match subscribe(&control, send.clone(), false, &stop) {
                Ok(x) => x,
                Err(e) => {
                    if let Ok(op) =
                        audio.WriteClientCharacteristicConfigurationDescriptorAsync(Cccd::None)
                    {
                        let _ = wait(op, &AtomicBool::new(false), "unsubscribe");
                    }
                    let _ = audio.RemoveValueChanged(at);
                    return Err(e);
                }
            };
            let mut p = Protocol::default();
            let session = (|| -> Result<(), String> {
                write(&write_char, CAPS, &stop)?;
                tx.send(Event::Connected(name.clone())).map_err(err)?;
                loop {
                    if stop.load(Ordering::Relaxed) {
                        break;
                    }
                    match recv.recv_timeout(Duration::from_millis(100)) {
                        Ok(Incoming::Disconnected) => {
                            let _ = tx.send(Event::Disconnected("BLE link disconnected".into()));
                            break;
                        }
                        Ok(Incoming::Audio(b)) => {
                            if p.active {
                                tx.send(Event::Data(b)).map_err(err)?
                            }
                        }
                        Ok(Incoming::Control(b)) => {
                            let (event, command) = p.control(&b)?;
                            if let Some(event) = event {
                                tx.send(event).map_err(err)?
                            }
                            if let Some(command) = command {
                                write(&write_char, &command, &stop)?
                            }
                        }
                        Err(mpsc::RecvTimeoutError::Timeout) => {}
                        Err(_) => break,
                    }
                }
                Ok(())
            })();
            if p.active {
                let _ = write(&write_char, &p.close_cmd(), &AtomicBool::new(false));
                let _ = tx.send(Event::Stop);
            }
            let clean = AtomicBool::new(false);
            for (c, t) in [(&audio, at), (&control, ct)] {
                if let Ok(op) = c.WriteClientCharacteristicConfigurationDescriptorAsync(Cccd::None)
                {
                    let _ = wait(op, &clean, "unsubscribe");
                }
                let _ = c.RemoveValueChanged(t);
            }
            session
        })();
        let _ = service.Close();
        inner
    })();
    let _ = device.RemoveConnectionStatusChanged(dev_token);
    let _ = device.Close();
    result
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn protocol_flow() {
        let mut p = Protocol::default();
        assert!(p.control(&[11, 1, 0, 2, 3, 0, 120]).is_ok());
        assert_eq!(p.control(&[8]).unwrap().1.unwrap(), vec![12, 0]);
        assert!(matches!(
            p.control(&[4, 0, 0, 7]).unwrap().0,
            Some(Event::Start(120))
        ));
        assert!(matches!(
            p.control(&[10, 0, 0, 0, 0xff, 0xfe, 5]).unwrap().0,
            Some(Event::Sync(-2, 5))
        ));
        assert_eq!(p.close_cmd(), vec![13, 7]);
        assert!(matches!(p.control(&[0]).unwrap().0, Some(Event::Stop)));
    }
    #[test]
    fn start_without_button_or_caps() {
        let mut p = Protocol::default();
        assert!(matches!(
            p.control(&[4, 0, 0, 9]).unwrap().0,
            Some(Event::Start(120))
        ));
        assert!(p.active);
        assert_eq!(p.close_cmd(), vec![13]);
        assert!(matches!(p.control(&[0]).unwrap().0, Some(Event::Stop)));
        assert!(!p.active);
    }
    #[test]
    fn press_before_caps_uses_legacy_open() {
        let mut p = Protocol::default();
        assert_eq!(p.control(&[8]).unwrap().1.unwrap(), vec![12, 0, 0]);
    }
    #[test]
    fn reject_8khz() {
        assert!(Protocol::default()
            .control(&[11, 1, 0, 1, 0, 0, 120])
            .is_err());
    }
}
