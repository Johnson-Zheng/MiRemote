#![windows_subsystem = "windows"]
mod shortcut;
use mi_audio::{Decoder, Output};
use mi_ble::Event;
use serde::Deserialize;
use shortcut::Hold;
use std::{
    env, fs,
    io::Write,
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc::{self, RecvTimeoutError},
        Arc, Mutex, OnceLock,
    },
    thread,
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};
use windows::{
    core::w,
    Win32::{
        Foundation::{CloseHandle, GetLastError, ERROR_ALREADY_EXISTS, WAIT_OBJECT_0},
        System::{
            Threading::{CreateEventW, CreateMutexW, WaitForSingleObject},
            WinRT::{RoInitialize, RoUninitialize, RO_INIT_MULTITHREADED},
        },
    },
};

#[derive(Deserialize)]
struct Settings {
    shortcut: bool,
    gain: i32,
    endpoint: String,
    hotkey: String,
    mode: String,
}

fn settings() -> Result<Settings, String> {
    let text = fs::read("settings.json").map_err(|e| e.to_string())?;
    let s: Settings = serde_json::from_slice(&text).map_err(|e| e.to_string())?;
    if !(0..=18).contains(&s.gain) {
        return Err("invalid gain".into());
    }
    Ok(s)
}

fn log_event(category: &str, message: &str) {
    static LOCK: OnceLock<Mutex<()>> = OnceLock::new();
    let Ok(_guard) = LOCK.get_or_init(|| Mutex::new(())).lock() else { return };
    let path = "runtime.log";
    if fs::metadata(path).is_ok_and(|m| m.len() >= 512 * 1024) {
        let _ = fs::remove_file("runtime.log.1");
        let _ = fs::rename(path, "runtime.log.1");
    }
    if let Ok(mut file) = fs::OpenOptions::new().create(true).append(true).open(path) {
        let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_secs();
        let entry = serde_json::json!({"time": now, "category": category, "message": message});
        let _ = writeln!(file, "{entry}");
    }
}

fn status(state: &str, info: &str) {
    let message = match state {
        "connecting" => "正在连接遥控器",
        "connected" => "遥控器已连接或语音已结束",
        "talking" => "语音会话开始",
        "waiting" => "连接断开，等待重连",
        "warning" => "语音处理遇到问题，请查看界面状态",
        "failed" => "组件启动失败，请查看界面状态",
        "stopping" => "正在停止",
        "off" => "已停止",
        _ => "状态已更新",
    };
    log_event("连接与语音", message);
    let body = serde_json::json!({"pid":std::process::id(),"state":state,"info":info});
    if fs::write("state.tmp", body.to_string()).is_ok() {
        let _ = fs::rename("state.tmp", "state.json");
    }
}

#[derive(Default)]
struct AudioStats {
    notifications: u64,
    written_samples: u64,
    peak: u16,
}

impl AudioStats {
    fn written(&mut self, samples: &[i16]) {
        self.written_samples = self.written_samples.saturating_add(samples.len() as u64);
        self.peak = self.peak.max(samples.iter().map(|sample| sample.unsigned_abs()).max().unwrap_or(0));
    }
}

struct Speech {
    output: Output,
    _hold: Option<Hold>,
    decoder: Decoder,
    last: Instant,
    stats: AudioStats,
}

impl Drop for Speech {
    fn drop(&mut self) {
        log_event("音频", &format!("会话统计：收到音频通知 {} 次，成功写入 {} 个样本，峰值 {}", self.stats.notifications, self.stats.written_samples, self.stats.peak));
    }
}
impl Speech {
    fn start(frame: usize) -> Result<Self, String> {
        let cfg = settings().map_err(|_| { log_event("配置", "语音配置读取失败"); "请重新打开设置，检查语音配置" })?;
        let output = Output::open(&cfg.endpoint).map_err(|_| { log_event("音频", "所选输出设备打开失败"); "请检查所选音频设备" })?;
        log_event("音频", "所选输出设备已打开");
        let hold = if cfg.shortcut {
            Some(
                Hold::start(&cfg.hotkey, &cfg.mode)
                    .map_err(|_| { log_event("快捷键", "语音快捷键未能按下"); "快捷键被占用或不可用，请检查设置" })?,
            )
        } else {
            None
        };
        if hold.is_some() { log_event("快捷键", "语音快捷键已启动"); }
        Ok(Self {
            output,
            _hold: hold,
            decoder: Decoder::new(cfg.gain as f32, frame),
            last: Instant::now(),
            stats: AudioStats::default(),
        })
    }
}

fn session(stop: Arc<AtomicBool>) -> (bool, String) {
    let (tx, rx) = mpsc::channel();
    let cancel = stop.clone();
    let ble = thread::spawn(move || {
        unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.map_err(|e| e.to_string())?;
        let r = mi_ble::run(tx, cancel);
        unsafe { RoUninitialize() };
        r
    });
    let mut connected = false;
    let mut speech: Option<Speech> = None;
    let mut device = String::new();
    let mut reason = String::new();
    while !stop.load(Ordering::Acquire) {
        if speech
            .as_ref()
            .is_some_and(|s| s.last.elapsed() > Duration::from_secs(3))
        {
            speech.take();
            status("warning", "语音中断，请松开后重试");
        }
        match rx.recv_timeout(Duration::from_millis(100)) {
            Ok(Event::Connected(name)) => {
                device = name;
                connected = true;
                status("connected", &device)
            }
            Ok(Event::Start(frame)) if speech.is_none() => match Speech::start(frame) {
                Ok(s) => {
                    speech = Some(s);
                    status("talking", &device)
                }
                Err(e) => status("warning", &e),
            },
            Ok(Event::Start(_)) => {}
            Ok(Event::Sync(p, i)) => {
                if let Some(s) = &mut speech {
                    s.decoder.sync(p, i)
                }
            }
            Ok(Event::Data(bytes)) => {
                if let Some(s) = &mut speech {
                    s.stats.notifications = s.stats.notifications.saturating_add(1);
                    let pcm = s.decoder.decode(&bytes);
                    if s.output.write(&pcm).is_err() {
                        speech.take();
                        log_event("音频", "输出设备写入失败");
                        status("warning", "音频输出中断，请检查所选设备")
                    } else {
                        s.stats.written(&pcm);
                        s.last = Instant::now()
                    }
                }
            }
            Ok(Event::Stop) => {
                if speech.take().is_some() {
                    log_event("音频", "语音会话结束，已释放输出和快捷键");
                    status("connected", &device)
                }
            }
            Ok(Event::Disconnected(s)) => {
                reason = s;
                break;
            }
            Err(RecvTimeoutError::Disconnected) => break,
            Err(RecvTimeoutError::Timeout) => {}
        }
    }
    drop(speech);
    if stop.load(Ordering::Acquire) {
        status("stopping", "")
    } else {
        status("waiting", &reason)
    }
    if let Err(err) = ble
        .join()
        .unwrap_or_else(|_| Err("BLE worker stopped".into()))
    {
        reason = err
    }
    (connected, reason)
}

fn run() -> windows::core::Result<()> {
    // Share the original launcher's mutex so both implementations cannot claim the device.
    let _guard = unsafe { CreateMutexW(None, false, w!("Local\\RemoteMicRC003_BridgeInstance"))? };
    if unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
        return Ok(());
    }
    let signal = unsafe { CreateEventW(None, true, false, w!("Local\\MiRemote2_Stop"))? };
    unsafe { RoInitialize(RO_INIT_MULTITHREADED)? };
    let stop = Arc::new(AtomicBool::new(false));
    let quit = stop.clone();
    let listener = thread::spawn(move || {
        let signal = unsafe {
            windows::Win32::System::Threading::OpenEventW(
                windows::Win32::System::Threading::SYNCHRONIZATION_SYNCHRONIZE,
                false,
                w!("Local\\MiRemote2_Stop"),
            )
        };
        if let Ok(h) = signal {
            while !quit.load(Ordering::Acquire) {
                if unsafe { WaitForSingleObject(h, 250) } == WAIT_OBJECT_0 {
                    quit.store(true, Ordering::Release);
                    break;
                }
            }
            unsafe {
                let _ = CloseHandle(h);
            }
        }
    });
    let tray_stop = stop.clone();
    let tray = thread::spawn(move || {
        if let Err(e) = mi_tray::run(tray_stop.clone()) {
            log_event("托盘", "通知区域启动失败");
            status("failed", &e);
            tray_stop.store(true, Ordering::Release)
        }
    });
    let keys_stop = stop.clone();
    let _ = fs::remove_file("keys-error.txt");
    let keys = thread::spawn(move || {
        log_event("按键", "遥控器按键检测正在启动");
        if let Err(err) = mi_keys::run(keys_stop) {
            log_event("按键", "遥控器按键检测失败，详情见界面");
            let _ = fs::write("keys-error.txt", err);
        } else {
            log_event("按键", "遥控器按键检测已停止");
        }
    });
    let mut delay = 5;
    while !stop.load(Ordering::Acquire) {
        status("connecting", "");
        let (connected, reason) = session(stop.clone());
        if stop.load(Ordering::Acquire) {
            break;
        }
        if connected {
            delay = 5
        }
        status("waiting", &reason);
        for _ in 0..delay * 10 {
            if stop.load(Ordering::Acquire) {
                break;
            }
            thread::sleep(Duration::from_millis(100));
        }
        delay = (delay * 2).min(60);
    }
    let _ = keys.join();
    let _ = tray.join();
    let _ = listener.join();
    status("off", "");
    unsafe {
        RoUninitialize();
        CloseHandle(signal)?;
        CloseHandle(_guard)?;
    }
    Ok(())
}
fn main() {
    let path = std::path::PathBuf::from(env::var_os("LOCALAPPDATA").unwrap()).join("MiRemote2");
    if fs::create_dir_all(&path)
        .and_then(|_| env::set_current_dir(&path))
        .is_err()
    {
        return;
    }
    if env::args().nth(1).as_deref() == Some("--endpoints") {
        if unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.is_err() {
            std::process::exit(1)
        }
        let devices = Output::endpoints();
        unsafe { RoUninitialize() };
        if let Ok(list) = devices {
            if fs::write("endpoints.json", serde_json::to_vec(&list).unwrap()).is_ok() {
                return;
            }
        }
        std::process::exit(1);
    }
    if let Err(e) = run() {
        log_event("程序", "主进程启动失败");
        status("failed", &e.to_string())
    }
}

#[cfg(test)]
mod audio_stats_tests {
    use super::AudioStats;

    #[test]
    fn tracks_written_samples_and_peak_without_storing_audio() {
        let mut stats = AudioStats::default();
        stats.written(&[]);
        stats.written(&[0, -17, 42]);
        stats.written(&[i16::MIN, 5]);
        assert_eq!(stats.written_samples, 5);
        assert_eq!(stats.peak, 32768);
    }

    #[test]
    fn counts_saturate() {
        let mut stats = AudioStats { written_samples: u64::MAX, ..Default::default() };
        stats.written(&[1]);
        assert_eq!(stats.written_samples, u64::MAX);
        assert_eq!(stats.peak, 1);
    }
}
