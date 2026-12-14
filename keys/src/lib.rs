use serde_json::{json, Value};
use std::{
    cell::RefCell,
    collections::{HashMap, HashSet},
    ffi::c_void,
    fs,
    io::Write,
    mem::{size_of, zeroed},
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicBool, Ordering},
        Arc,
    },
    thread,
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};
type Handle = *mut c_void;
type Window = Handle;
#[repr(C)]
#[derive(Clone, Copy)]
struct RawDevice {
    page: u16,
    usage: u16,
    flags: u32,
    target: Window,
}
#[repr(C)]
#[derive(Clone, Copy)]
struct Header {
    kind: u32,
    size: u32,
    device: Handle,
    wparam: usize,
}
#[repr(C)]
struct WindowClass {
    style: u32,
    proc: Option<unsafe extern "system" fn(Window, u32, usize, isize) -> isize>,
    cls_extra: i32,
    wnd_extra: i32,
    instance: Handle,
    icon: Handle,
    cursor: Handle,
    background: Handle,
    menu: *const u16,
    name: *const u16,
}
#[repr(C)]
#[derive(Default)]
struct Point {
    x: i32,
    y: i32,
}
#[repr(C)]
#[derive(Default)]
struct Message {
    hwnd: Window,
    msg: u32,
    wparam: usize,
    lparam: isize,
    time: u32,
    point: Point,
    private: u32,
}
#[repr(C)]
#[derive(Clone, Copy)]
struct KeyboardInput {
    vk: u16,
    scan: u16,
    flags: u32,
    time: u32,
    extra: usize,
}
#[repr(C)]
#[derive(Clone, Copy)]
struct MouseInput {
    x: i32,
    y: i32,
    data: u32,
    flags: u32,
    time: u32,
    extra: usize,
}
#[repr(C)]
#[derive(Clone, Copy)]
union InputData {
    keyboard: KeyboardInput,
    mouse: MouseInput,
}
#[repr(C)]
#[derive(Clone, Copy)]
struct Input {
    kind: u32,
    data: InputData,
}
#[link(name = "user32")]
extern "system" {
    fn RegisterClassW(class: *const WindowClass) -> u16;
    fn UnregisterClassW(class: *const u16, instance: Handle) -> i32;
    fn CreateWindowExW(
        ex: u32,
        class: *const u16,
        name: *const u16,
        style: u32,
        x: i32,
        y: i32,
        w: i32,
        h: i32,
        parent: Window,
        menu: Handle,
        instance: Handle,
        param: *const c_void,
    ) -> Window;
    fn DestroyWindow(hwnd: Window) -> i32;
    fn DefWindowProcW(hwnd: Window, msg: u32, wp: usize, lp: isize) -> isize;
    fn RegisterRawInputDevices(devices: *const RawDevice, count: u32, size: u32) -> i32;
    fn GetRawInputData(
        input: Handle,
        command: u32,
        data: *mut c_void,
        size: *mut u32,
        header: u32,
    ) -> u32;
    fn GetRawInputDeviceInfoW(
        device: Handle,
        command: u32,
        data: *mut c_void,
        size: *mut u32,
    ) -> u32;
    fn PeekMessageW(msg: *mut Message, hwnd: Window, min: u32, max: u32, remove: u32) -> i32;
    fn TranslateMessage(msg: *const Message) -> i32;
    fn DispatchMessageW(msg: *const Message) -> isize;
    fn SendInput(count: u32, inputs: *const Input, size: i32) -> u32;
    fn RegisterHotKey(hwnd: Window, id: i32, modifiers: u32, vk: u32) -> i32;
    fn UnregisterHotKey(hwnd: Window, id: i32) -> i32;
    fn GetForegroundWindow() -> Window;
    fn GetWindowThreadProcessId(hwnd: Window, pid: *mut u32) -> u32;
}
#[link(name = "shell32")]
extern "system" {
    fn ShellExecuteW(
        hwnd: Window,
        verb: *const u16,
        file: *const u16,
        params: *const u16,
        dir: *const u16,
        show: i32,
    ) -> Handle;
}
#[link(name = "kernel32")]
extern "system" {
    fn GetModuleHandleW(name: *const u16) -> Handle;
    fn OpenProcess(access: u32, inherit: i32, pid: u32) -> Handle;
    fn QueryFullProcessImageNameW(
        process: Handle,
        flags: u32,
        name: *mut u16,
        size: *mut u32,
    ) -> i32;
    fn CloseHandle(handle: Handle) -> i32;
}
struct Button {
    name: &'static str,
    translated: bool,
}
impl From<&'static str> for Button {
    fn from(name: &'static str) -> Self {
        Self { name, translated: false }
    }
}
thread_local! { static EDGES:RefCell<Vec<(Button,bool)>>=const { RefCell::new(Vec::new()) }; static HID:RefCell<HashMap<usize,HashSet<u16>>>=RefCell::new(HashMap::new()); }
fn token_present(path: &str, token: &str) -> bool {
    path.match_indices(token).any(|(at, _)| {
        let end = at + token.len();
        path.as_bytes()
            .get(end)
            .is_none_or(|b| !b.is_ascii_alphanumeric())
    })
}
fn matches_device(path: &str) -> bool {
    let path = path.to_ascii_lowercase();
    (token_present(&path, "vid_2717") && token_present(&path, "pid_32b8"))
        || ((token_present(&path, "dev_vid&012717") || token_present(&path, "dev_vid&002717"))
            && token_present(&path, "pid&32b8"))
}

fn keyboard_button(v: u16, scan: u16) -> Option<Button> {
    // Only called for the matched RC003. RemoteMapper emits F13–F20 instead of native keys.
    const TRANSLATED: [&str; 8] = [
        "volume_up", "volume_down", "back", "home", "menu", "tv", "power", "mic",
    ];
    if (0x7c..=0x83).contains(&v) {
        return Some(Button { name: TRANSLATED[(v - 0x7c) as usize], translated: true });
    }
    button_vk(v, scan).map(Button::from)
}
fn button_vk(v: u16, scan: u16) -> Option<&'static str> {
    match v {
        0x74 => Some("mic"),
        0x27 => Some("right"),
        0x25 => Some("left"),
        0x28 => Some("down"),
        0x26 => Some("up"),
        0x0d => Some("ok"),
        0x24 => Some("home"),
        0x5d => Some("menu"),
        0xc0 => Some("tv"),
        0x5f => Some("power"),
        0xad => Some("volume_mute"),
        0xaf => Some("volume_up"),
        0xae => Some("volume_down"),
        0xa6 => Some("back"),
        0xff => match scan {
            0x5e => Some("power"),
            0x6a => Some("back"),
            0x30 => Some("volume_up"),
            0x2e => Some("volume_down"),
            0x20 => Some("volume_mute"),
            _ => None,
        },
        _ => None,
    }
}
fn button_usage(u: u16) -> Option<&'static str> {
    match u {
        0x3e => Some("mic"),
        0xf1 => Some("back"),
        0x28 => Some("ok"),
        0x35 => Some("tv"),
        0x4a => Some("home"),
        0x4f => Some("right"),
        0x50 => Some("left"),
        0x51 => Some("down"),
        0x52 => Some("up"),
        0x65 => Some("menu"),
        0x66 => Some("power"),
        0x7f => Some("volume_mute"),
        0x80 => Some("volume_up"),
        0x81 => Some("volume_down"),
        _ => None,
    }
}
fn u16_at(b: &[u8], i: usize) -> u16 {
    u16::from_le_bytes([b[i], b[i + 1]])
}
unsafe fn device_path(h: Handle) -> Option<String> {
    let mut n = 0u32;
    if GetRawInputDeviceInfoW(h, 0x20000007, std::ptr::null_mut(), &mut n) == u32::MAX
        || n == 0
        || n > 32768
    {
        return None;
    }
    let mut b = vec![0u16; n as usize + 1];
    let got = GetRawInputDeviceInfoW(h, 0x20000007, b.as_mut_ptr().cast(), &mut n);
    if got == u32::MAX {
        return None;
    }
    let end = b.iter().position(|x| *x == 0).unwrap_or(b.len());
    Some(String::from_utf16_lossy(&b[..end]))
}
unsafe extern "system" fn wndproc(w: Window, m: u32, wp: usize, lp: isize) -> isize {
    if m == 0xff {
        let mut n = 0;
        let h = size_of::<Header>() as u32;
        if GetRawInputData(lp as Handle, 0x10000003, std::ptr::null_mut(), &mut n, h) == 0
            && n >= h
            && n < 65536
        {
            let mut bytes = vec![0u64; (n as usize).div_ceil(8)];
            if GetRawInputData(
                lp as Handle,
                0x10000003,
                bytes.as_mut_ptr().cast(),
                &mut n,
                h,
            ) != u32::MAX
            {
                let header = std::ptr::read_unaligned(bytes.as_ptr().cast::<Header>());
                let remote = !header.device.is_null()
                    && device_path(header.device).is_some_and(|p| matches_device(&p));
                let all = std::slice::from_raw_parts(bytes.as_ptr().cast::<u8>(), n as usize);
                let body = &all[h as usize..];
                if !header.device.is_null() && header.kind == 1 && body.len() >= 16 && u16_at(body, 6) == 0x74 {
                    let down = u16_at(body, 2) & 1 == 0;
                    if remote {
                        REMOTE_F5.set(down);
                    } else {
                        OTHER_F5.with_borrow_mut(|held| {
                            if down { held.insert(header.device as usize); }
                            else { held.remove(&(header.device as usize)); }
                        });
                    }
                }
                if remote {
                    if header.kind == 1 && body.len() >= 16 {
                        let scan = u16_at(body, 0);
                        let flags = u16_at(body, 2);
                        let vk = u16_at(body, 6);
                        if let Some(b) = keyboard_button(vk, scan) {
                            EDGES.with(|q| q.borrow_mut().push((b, flags & 1 == 0)));
                        }
                    }
                    if header.kind == 2 && body.len() >= 8 {
                        let size = u32::from_le_bytes(body[0..4].try_into().unwrap()) as usize;
                        let count = u32::from_le_bytes(body[4..8].try_into().unwrap()) as usize;
                        if size > 0
                            && count <= 64
                            && size.checked_mul(count).is_some_and(|x| x <= body.len() - 8)
                        {
                            for report in body[8..8 + size * count].chunks_exact(size) {
                                let payload = match report {
                                    [1, 0, 0, rest @ ..] if rest.len() == 6 => Some(rest),
                                    [1, rest @ ..] if rest.len() == 6 => Some(rest),
                                    x if x.len() == 6 => Some(x),
                                    _ => None,
                                };
                                if let Some(data) = payload {
                                    let current: HashSet<u16> = (0..3)
                                        .map(|i| u16_at(data, i * 2))
                                        .filter(|x| button_usage(*x).is_some())
                                        .collect();
                                    HID.with(|h| {
                                        let mut h = h.borrow_mut();
                                        let old = h.entry(header.device as usize).or_default();
                                        for u in current.difference(old) {
                                            if let Some(b) = button_usage(*u) {
                                                EDGES
                                                    .with(|q| q.borrow_mut().push((b.into(), true)))
                                            }
                                        }
                                        for u in old.difference(&current) {
                                            if let Some(b) = button_usage(*u) {
                                                EDGES.with(|q| {
                                                    q.borrow_mut().push((b.into(), false))
                                                })
                                            }
                                        }
                                        *old = current;
                                    });
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    DefWindowProcW(w, m, wp, lp)
}
fn local_dir() -> Result<PathBuf, String> {
    std::env::var_os("LOCALAPPDATA")
        .map(|x| PathBuf::from(x).join("MiRemote2"))
        .ok_or("LOCALAPPDATA unavailable".into())
}
fn read_json(path: &Path) -> Value {
    fs::read_to_string(path)
        .ok()
        .and_then(|s| serde_json::from_str(s.trim_start_matches('\u{feff}')).ok())
        .unwrap_or(json!({}))
}
fn default_action(b: &str) -> Option<&'static str> {
    match b {
        "mic" => Some("voice"),
        "power" => Some("escape"),
        "back" => Some("delete_backward"),
        "home" => Some("show_desktop"),
        "menu" => Some("context_menu"),
        "tv" => Some("app_switcher"),
        "up" => Some("arrow_up"),
        "down" => Some("arrow_down"),
        "left" => Some("arrow_left"),
        "right" => Some("arrow_right"),
        "ok" => Some("return"),
        "volume_up" => Some("system_volume_up"),
        "volume_down" => Some("system_volume_down"),
        _ => None,
    }
}
fn native(b: &str, kind: &str) -> bool {
    matches!(
        (b, kind),
        ("up", "arrow_up")
            | ("down", "arrow_down")
            | ("left", "arrow_left")
            | ("right", "arrow_right")
            | ("ok", "return")
            | ("volume_up", "system_volume_up")
            | ("volume_down", "system_volume_down")
            | ("volume_mute", "system_volume_mute")
    )
}
fn profile_exe(path: &str) -> String {
    let path = path.to_lowercase();
    // The Codex MSIX currently hosts the desktop window in app\ChatGPT.exe.
    if path.contains(r"\windowsapps\openai.codex_")
        && path.ends_with(r"__2p2nqsd0c76g0\app\chatgpt.exe")
    {
        return "codex.exe".to_owned();
    }
    path.rsplit(['\\', '/']).next().unwrap_or("").to_owned()
}
unsafe fn foreground() -> (usize, String) {
    let w = GetForegroundWindow();
    if w.is_null() {
        return (0, String::new());
    }
    let mut pid = 0;
    GetWindowThreadProcessId(w, &mut pid);
    let p = OpenProcess(0x1000, 0, pid);
    if p.is_null() {
        return (w as usize, String::new());
    }
    let mut buf = vec![0u16; 32768];
    let mut n = buf.len() as u32;
    let ok = QueryFullProcessImageNameW(p, 0, buf.as_mut_ptr(), &mut n) != 0;
    CloseHandle(p);
    let name = if ok {
        profile_exe(&String::from_utf16_lossy(&buf[..n as usize]))
    } else {
        String::new()
    };
    (w as usize, name)
}
fn profile<'a>(doc: &'a Value, exe: &str) -> Option<&'a Value> {
    if !doc.get("enabled").and_then(Value::as_bool).unwrap_or(false)
        || doc.get("schema_version")?.as_u64()? != 1
    {
        return None;
    }
    doc.get("profiles")?.as_array()?.iter().find(|p| {
        p.get("executables")
            .and_then(Value::as_array)
            .is_some_and(|a| {
                a.iter()
                    .any(|x| x.as_str().is_some_and(|s| s.eq_ignore_ascii_case(exe)))
            })
    })
}
fn action(base: &Value, profile: Option<&Value>, b: &str, gesture: &str) -> Value {
    fn get(d: &Value, b: &str, g: &str) -> Option<Value> {
        if g == "single_click" {
            d.get("bindings").and_then(|x| x.get(b)).cloned()
        } else {
            d.get("secondary_bindings")
                .and_then(|x| x.get(b))
                .and_then(|x| x.get(g))
                .cloned()
        }
    }
    profile
        .and_then(|d| get(d, b, gesture))
        .or_else(|| get(base, b, gesture))
        .unwrap_or_else(|| {
            if gesture == "single_click" {
                json!({"kind":default_action(b).unwrap_or("disabled")})
            } else {
                json!({"kind":"disabled"})
            }
        })
}
fn vk(s: &str) -> Option<u16> {
    let s = s.to_ascii_lowercase();
    if s.len() == 1 {
        let c = s.as_bytes()[0];
        if c.is_ascii_alphanumeric() {
            return Some(c.to_ascii_uppercase() as u16);
        }
    }
    Some(match s.as_str() {
        "ctrl" | "control" | "lctrl" | "left_ctrl" => 0xa2,
        "rctrl" | "right_ctrl" => 0xa3,
        "shift" | "lshift" | "left_shift" => 0xa0,
        "rshift" | "right_shift" => 0xa1,
        "alt" | "lalt" | "left_alt" => 0xa4,
        "ralt" | "right_alt" => 0xa5,
        "win" | "lwin" | "left_win" => 0x5b,
        "rwin" | "right_win" => 0x5c,
        "tab" => 9,
        "enter" | "return" => 13,
        "escape" | "esc" => 27,
        "space" => 32,
        "backspace" | "delete_backward" => 8,
        "delete" => 46,
        "up" => 38,
        "down" => 40,
        "left" => 37,
        "right" => 39,
        "pageup" | "page_up" => 33,
        "pagedown" | "page_down" => 34,
        "home" => 36,
        "end" => 35,
        "insert" => 45,
        "f1" => 112,
        "f2" => 113,
        "f3" => 114,
        "f4" => 115,
        "f5" => 116,
        "f6" => 117,
        "f7" => 118,
        "f8" => 119,
        "f9" => 120,
        "f10" => 121,
        "f11" => 122,
        "f12" => 123,
        "semicolon" | ";" => 0xba,
        "equals" | "=" => 0xbb,
        "comma" | "," => 0xbc,
        "minus" | "-" => 0xbd,
        "period" | "." => 0xbe,
        "slash" | "/" => 0xbf,
        "backtick" | "`" => 0xc0,
        "left_bracket" | "[" => 0xdb,
        "backslash" | "\\" => 0xdc,
        "right_bracket" | "]" => 0xdd,
        "quote" | "'" => 0xde,
        "volume_mute" => 0xad,
        "volume_down" => 0xae,
        "volume_up" => 0xaf,
        "media_next" => 0xb0,
        "media_previous" => 0xb1,
        "media_stop" => 0xb2,
        "media_play_pause" => 0xb3,
        "browser_back" => 0xa6,
        "browser_forward" => 0xa7,
        "apps" => 0x5d,
        "caps_lock" => 0x14,
        "num_lock" => 0x90,
        "scroll_lock" => 0x91,
        "print_screen" => 0x2c,
        "pause" => 0x13,
        "numpad_multiply" => 0x6a,
        "numpad_add" => 0x6b,
        "numpad_subtract" => 0x6d,
        "numpad_decimal" => 0x6e,
        "numpad_divide" => 0x6f,
        x if x.starts_with('f') && x[1..].parse::<u16>().is_ok_and(|n| (13..=24).contains(&n)) => {
            0x6f + x[1..].parse::<u16>().ok()?
        }
        x if x.starts_with("numpad") && x[6..].parse::<u16>().is_ok_and(|n| n < 10) => {
            0x60 + x[6..].parse::<u16>().ok()?
        }
        x if x.starts_with("vk_") && x.len() == 5 => u16::from_str_radix(&x[3..], 16).ok()?,
        _ => return None,
    })
}
fn key_token(s: &str) -> Option<Vec<u16>> {
    let shifted = match s {
        "!" => Some(b'1'),
        "@" => Some(b'2'),
        "#" => Some(b'3'),
        "$" => Some(b'4'),
        "%" => Some(b'5'),
        "^" => Some(b'6'),
        "&" => Some(b'7'),
        "*" => Some(b'8'),
        "(" => Some(b'9'),
        ")" => Some(b'0'),
        _ => None,
    };
    if let Some(x) = shifted {
        return Some(vec![0xa0, x as u16]);
    }
    let shifted_punct = match s {
        "+" => Some(0xbb),
        "_" => Some(0xbd),
        "{" => Some(0xdb),
        "}" => Some(0xdd),
        "|" => Some(0xdc),
        ":" => Some(0xba),
        "\"" => Some(0xde),
        "<" => Some(0xbc),
        ">" => Some(0xbe),
        "?" => Some(0xbf),
        "~" => Some(0xc0),
        _ => None,
    };
    if let Some(x) = shifted_punct {
        return Some(vec![0xa0, x]);
    }
    vk(s).map(|x| vec![x])
}
fn keys(a: &Value) -> Option<Vec<u16>> {
    let kind = a.get("kind")?.as_str()?;
    Some(match kind {
        "key_combo" => {
            let mut out = Vec::new();
            for item in a.get("keys")?.as_array()? {
                for vk in key_token(item.as_str()?)? {
                    if vk != 0xa0 || !out.contains(&0xa0) {
                        out.push(vk);
                    }
                }
            }
            out
        }
        "escape" => vec![27],
        "return" => vec![13],
        "arrow_up" => vec![38],
        "arrow_down" => vec![40],
        "arrow_left" => vec![37],
        "arrow_right" => vec![39],
        "delete_backward" => vec![8],
        "show_desktop" => vec![0x5b, 68],
        "context_menu" => vec![0xa0, 121],
        "app_switcher" => vec![0xa4, 9],
        "system_volume_up" => vec![0xaf],
        "system_volume_down" => vec![0xae],
        "system_volume_mute" => vec![0xad],
        "play_pause" => vec![0xb3],
        _ => return None,
    })
}
fn unix_ms() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis() as u64
}
fn is_detection(dir: &Path) -> bool {
    read_json(&dir.join("detect.json"))
        .get("until")
        .and_then(Value::as_u64)
        .is_some_and(|x| x > unix_ms())
}
fn executable(kind: &str) -> Option<String> {
    if kind == "open_codex" {
        return Some("shell:AppsFolder\\OpenAI.Codex_2p2nqsd0c76g0!App".into());
    }
    if kind == "open_remote_mic" {
        return std::env::current_exe()
            .ok()
            .map(|p| p.with_file_name("MiRemote.exe"))
            .filter(|p| p.is_file())
            .map(|p| p.to_string_lossy().into_owned());
    }
    let paths: &[(&str, &str)] = match kind {
        "open_cursor" => &[("LOCALAPPDATA", r"Programs\cursor\Cursor.exe")],
        "open_claude" => &[("LOCALAPPDATA", r"Programs\Claude\Claude.exe")],
        "open_cmux" => &[("LOCALAPPDATA", r"Programs\cmux\cmux.exe")],
        "open_wechat" => &[
            ("ProgramFiles", r"Tencent\Weixin\Weixin.exe"),
            ("ProgramFiles(x86)", r"Tencent\WeChat\WeChat.exe"),
        ],
        "open_slack" => &[
            ("LOCALAPPDATA", r"slack\slack.exe"),
            ("LOCALAPPDATA", r"Programs\Slack\slack.exe"),
        ],
        "open_wecom" => &[
            ("ProgramFiles(x86)", r"WXWork\WXWork.exe"),
            ("ProgramFiles", r"WXWork\WXWork.exe"),
        ],
        "open_netease_music" => &[
            ("ProgramFiles", r"NetEase\CloudMusic\cloudmusic.exe"),
            ("ProgramFiles(x86)", r"NetEase\CloudMusic\cloudmusic.exe"),
        ],
        "open_chrome" => &[
            ("ProgramFiles", r"Google\Chrome\Application\chrome.exe"),
            ("LOCALAPPDATA", r"Google\Chrome\Application\chrome.exe"),
        ],
        "open_edge" => &[
            (
                "ProgramFiles(x86)",
                r"Microsoft\Edge\Application\msedge.exe",
            ),
            ("ProgramFiles", r"Microsoft\Edge\Application\msedge.exe"),
        ],
        "open_zed" => &[("LOCALAPPDATA", r"Programs\Zed\Zed.exe")],
        _ => return None,
    };
    paths.iter().find_map(|(root, rel)| {
        std::env::var_os(root)
            .map(PathBuf::from)
            .map(|p| p.join(rel))
            .filter(|p| p.is_file())
            .map(|p| p.to_string_lossy().into_owned())
    })
}
fn execute(dir: &Path, b: &str, a: &Value, context: usize, translated: bool) -> String {
    if is_detection(dir) {
        return "检测模式，未执行映射".into();
    }
    if b == "mic" {
        return "语音由蓝牙处理，系统可能接收 F5".into();
    }
    let kind = a.get("kind").and_then(Value::as_str).unwrap_or("disabled");
    if !read_json(&dir.join("settings.json"))
        .get("remap")
        .and_then(Value::as_bool)
        .unwrap_or(false)
    {
        return "映射关闭，未执行".into();
    }
    if kind == "disabled" {
        return "未配置动作".into();
    }
    if !translated && native(b, kind) {
        return "使用系统原生按键".into();
    }
    if context == 0 || unsafe { GetForegroundWindow() } as usize != context {
        return "前台窗口已变化，未执行".into();
    }
    if kind.starts_with("open_") {
        let Some(target) = executable(kind) else {
            return "找不到已支持的应用".into();
        };
        let t: Vec<u16> = target.encode_utf16().chain(Some(0)).collect();
        let result = unsafe {
            ShellExecuteW(
                std::ptr::null_mut(),
                std::ptr::null(),
                t.as_ptr(),
                std::ptr::null(),
                std::ptr::null(),
                1,
            )
        } as isize;
        return if result > 32 {
            "已请求打开应用".into()
        } else {
            format!("打开应用失败（代码 {}）", result)
        };
    }
    let Some(ks) = keys(a) else {
        return "快捷键或动作不受支持".into();
    };
    if ks.is_empty() || ks.len() > 8 {
        return "快捷键格式无效".into();
    }
    let mut inputs = Vec::with_capacity(ks.len() * 2);
    for &k in &ks {
        inputs.push(Input {
            kind: 1,
            data: InputData {
                keyboard: KeyboardInput {
                    vk: k,
                    scan: 0,
                    flags: if matches!(k, 0xa3 | 0xa5 | 0x5b | 0x5c | 33..=40 | 45 | 46) {
                        1
                    } else {
                        0
                    },
                    time: 0,
                    extra: 0,
                },
            },
        })
    }
    for &k in ks.iter().rev() {
        inputs.push(Input {
            kind: 1,
            data: InputData {
                keyboard: KeyboardInput {
                    vk: k,
                    scan: 0,
                    flags: 2 | if matches!(k, 0xa3 | 0xa5 | 0x5b | 0x5c | 33..=40 | 45 | 46) {
                        1
                    } else {
                        0
                    },
                    time: 0,
                    extra: 0,
                },
            },
        })
    }
    let sent = unsafe {
        SendInput(
            inputs.len() as u32,
            inputs.as_ptr(),
            size_of::<Input>() as i32,
        )
    };
    if sent == inputs.len() as u32 {
        "已发送快捷键".into()
    } else {
        let releases: Vec<_> = inputs[ks.len()..].to_vec();
        unsafe {
            SendInput(
                releases.len() as u32,
                releases.as_ptr(),
                size_of::<Input>() as i32,
            );
        }
        format!(
            "快捷键仅发送 {} / {} 个事件，已尝试释放按键",
            sent,
            inputs.len()
        )
    }
}
thread_local! {
    // Only track F5, so a physical keyboard holding it never gets a synthetic release.
    static OTHER_F5: RefCell<HashSet<usize>> = RefCell::new(HashSet::new());
    static REMOTE_F5: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
}
struct F5Guard {
    hwnd: Window,
    registered: bool,
    started: Option<Instant>,
}
impl F5Guard {
    fn press(&mut self, dir: &Path, detected: bool) -> String {
        if detected
            || !read_json(&dir.join("settings.json"))
                .get("f5_guard")
                .and_then(Value::as_bool)
                .unwrap_or(false)
        {
            return String::new();
        }
        if self.registered {
            return "F5限时抑制已启用".into();
        }
        if unsafe { RegisterHotKey(self.hwnd, 0x4d52, 0x4000, 0x74) } != 0 {
            self.registered = true;
            self.started = Some(Instant::now());
            // WeType ignores the modifier chord while the remote's F5 is down.
            if REMOTE_F5.get() && OTHER_F5.with_borrow(HashSet::is_empty) {
                let release = Input {
                    kind: 1,
                    data: InputData {
                        keyboard: KeyboardInput { vk: 0x74, scan: 0x3f, flags: 2, time: 0, extra: 0 },
                    },
                };
                if unsafe { SendInput(1, &release, size_of::<Input>() as i32) } == 1 {
                    return "已释放遥控器 F5 并限时抑制连发".into();
                }
            }
            "F5限时抑制已启用，首个按键可能已送达".into()
        } else {
            "F5抑制注册失败，保留系统原生行为".into()
        }
    }
    fn release(&mut self) {
        if self.registered {
            unsafe {
                UnregisterHotKey(self.hwnd, 0x4d52);
            }
            self.registered = false;
            self.started = None;
        }
    }
    fn poll(&mut self, dir: &Path) {
        if self.registered
            && (is_detection(dir)
                || !read_json(&dir.join("settings.json"))
                    .get("f5_guard")
                    .and_then(Value::as_bool)
                    .unwrap_or(false)
                || self
                    .started
                    .is_some_and(|t| t.elapsed() >= Duration::from_secs(12)))
        {
            self.release();
        }
    }
}
impl Drop for F5Guard {
    fn drop(&mut self) {
        self.release();
    }
}
#[derive(Default)]
struct Detector {
    until: u64,
    counts: HashMap<String, u64>,
    seq: u64,
    down: HashSet<String>,
}
impl Detector {
    fn update(&mut self, dir: &Path, b: &str, down: bool) -> Option<bool> {
        let until = read_json(&dir.join("detect.json"))
            .get("until")
            .and_then(Value::as_u64)
            .unwrap_or(0);
        if self.until != until {
            self.until = until;
            self.counts.clear();
        }
        let detected = until > unix_ms();
        if down {
            if !self.down.insert(b.to_owned()) {
                return None;
            }
            self.seq += 1;
            if detected {
                *self.counts.entry(b.to_owned()).or_default() += 1;
            }
            let _ = fs::create_dir_all(dir);
            let _ = fs::write(
                dir.join("last_key.json"),
                json!({"button":b,"time":unix_ms(),"seq":self.seq,"counts":self.counts})
                    .to_string(),
            );
        } else if !self.down.remove(b) {
            return None;
        }
        Some(detected)
    }
}
struct Press {
    translated: bool,
    started: Instant,
    released: Option<Instant>,
    long_done: bool,
    second: bool,
    hwnd: usize,
    profile: String,
    detected: bool,
    guard_status: String,
    settings: Value,
    base: Value,
    profiles: Value,
    cancelled: bool,
    immediate: bool,
    single: Value,
    double: Value,
    long: Value,
}
fn activity(dir: &Path, button: &str, gesture: &str, profile: &str, action: &Value, result: &str) {
    let _ = fs::create_dir_all(dir);
    let path = dir.join("activity.jsonl");
    if fs::metadata(&path).is_ok_and(|m| m.len() > 131072) {
        if let Ok(content) = fs::read_to_string(&path) {
            let lines: Vec<_> = content.lines().collect();
            let keep = lines.len().saturating_sub(199);
            let _ = fs::write(&path, format!("{}\n", lines[keep..].join("\n")));
        }
    }
    let kind = action
        .get("kind")
        .and_then(Value::as_str)
        .filter(|s| s.len() <= 64)
        .unwrap_or("disabled");
    let keys: Vec<_> = action
        .get("keys")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .take(8)
        .filter_map(|v| v.as_str().filter(|s| s.len() <= 32))
        .collect();
    let safe_action = json!({"kind":kind,"keys":keys});
    if let Ok(mut file) = fs::OpenOptions::new().create(true).append(true).open(path) {
        let _ = writeln!(
            file,
            "{}",
            json!({"time":unix_ms(),"button":button,"gesture":gesture,"profile":profile,"action":safe_action,"result":result})
        );
    }
}
fn configured(action: &Value) -> bool {
    action
        .get("kind")
        .and_then(Value::as_str)
        .is_some_and(|k| k != "disabled" && k != "voice")
}
fn changed(dir: &Path, p: &Press) -> bool {
    read_json(&dir.join("settings.json")) != p.settings
        || read_json(&dir.join("key_bindings.json")) != p.base
        || read_json(&dir.join("app_profiles.json")) != p.profiles
}
fn fire(dir: &Path, b: &str, gesture: &str, p: &Press) {
    let action = match gesture {
        "long_press" => &p.long,
        "double_click" => &p.double,
        _ => &p.single,
    };
    let mut result = if p.detected || is_detection(dir) {
        "检测模式，未执行映射".to_string()
    } else if b == "mic" {
        if p.translated { "语音由蓝牙处理" } else { "语音由蓝牙处理，系统可能接收 F5" }.to_string()
    } else if !p
        .settings
        .get("remap")
        .and_then(Value::as_bool)
        .unwrap_or(false)
    {
        "映射关闭，未执行".to_string()
    } else if p.cancelled || changed(dir, p) {
        "设置已变化，未执行".to_string()
    } else {
        execute(dir, b, action, p.hwnd, p.translated)
    };
    if !p.guard_status.is_empty() {
        result.push('；');
        result.push_str(&p.guard_status);
    }
    activity(dir, b, gesture, &p.profile, action, &result);
}
fn timers(states: &mut HashMap<String, Press>, dir: &Path) {
    let now = Instant::now();
    let mut remove = Vec::new();
    for (button, s) in states.iter_mut() {
        if !s.immediate && !s.detected && !s.cancelled && changed(dir, s) {
            s.cancelled = true;
        }
        if !s.immediate
            && s.released.is_none()
            && !s.long_done
            && (s.detected || configured(&s.long))
            && now.duration_since(s.started) >= Duration::from_millis(550)
        {
            fire(dir, button, "long_press", s);
            s.long_done = true;
        }
        if let Some(t) = s.released {
            if now.duration_since(t) >= Duration::from_millis(300) {
                fire(dir, button, "single_click", s);
                remove.push(button.clone());
            }
        }
    }
    for b in remove {
        states.remove(&b);
    }
}
fn edge(
    states: &mut HashMap<String, Press>,
    detector: &mut Detector,
    guard: &mut F5Guard,
    dir: &Path,
    button: Button,
    down: bool,
) {
    let b = button.name.to_owned();
    let Some(detected) = detector.update(dir, &b, down) else {
        return;
    };
    if !down && b == "mic" {
        guard.release();
    }
    if down {
        let guard_status = if b == "mic" && !button.translated {
            guard.press(dir, detected)
        } else {
            String::new()
        };
        if states
            .get(&b)
            .and_then(|s| s.released)
            .is_some_and(|t| t.elapsed() >= Duration::from_millis(300))
        {
            if let Some(mut old) = states.remove(&b) {
                if changed(dir, &old) {
                    old.cancelled = true
                }
                fire(dir, &b, "single_click", &old);
            }
        }
        if let Some(s) = states.get_mut(&b) {
            if s.released.is_some() {
                s.second = true;
                s.released = None;
                s.started = Instant::now();
                s.detected |= detected;
                if changed(dir, s) {
                    s.cancelled = true;
                }
                if !guard_status.is_empty() {
                    s.guard_status = guard_status;
                }
            }
            return;
        }
        let (hwnd, exe) = unsafe { foreground() };
        let settings = read_json(&dir.join("settings.json"));
        let base = read_json(&dir.join("key_bindings.json"));
        let profiles = read_json(&dir.join("app_profiles.json"));
        let p = profile(&profiles, &exe);
        let profile = p
            .and_then(|x| x.get("id"))
            .and_then(Value::as_str)
            .filter(|x| {
                x.len() <= 64
                    && x.chars()
                        .all(|c| c.is_ascii_alphanumeric() || "-_".contains(c))
            })
            .unwrap_or("global")
            .to_string();
        let single = action(&base, p, &b, "single_click");
        let double = action(&base, p, &b, "double_click");
        let long = action(&base, p, &b, "long_press");
        let immediate = !detected && (b == "mic" || (!configured(&double) && !configured(&long)));
        let state = Press {
            translated: button.translated,
            started: Instant::now(),
            released: None,
            long_done: false,
            second: false,
            hwnd,
            profile,
            detected,
            guard_status,
            settings,
            base,
            profiles,
            cancelled: false,
            immediate,
            single,
            double,
            long,
        };
        if immediate {
            fire(dir, &b, "single_click", &state);
        }
        states.insert(b, state);
    } else if let Some(mut s) = states.remove(&b) {
        s.detected |= detected;
        if changed(dir, &s) {
            s.cancelled = true;
        }
        if s.immediate || s.long_done {
            return;
        }
        if s.second {
            fire(dir, &b, "double_click", &s);
            return;
        }
        if s.detected || configured(&s.double) {
            s.released = Some(Instant::now());
            states.insert(b, s);
        } else {
            fire(dir, &b, "single_click", &s);
        }
    }
}

pub fn run(stop: Arc<AtomicBool>) -> Result<(), String> {
    let dir = local_dir()?;
    let class: Vec<u16> = "MiRemote2RawInput\0".encode_utf16().collect();
    let module = unsafe { GetModuleHandleW(std::ptr::null()) };
    let wc = WindowClass {
        style: 0,
        proc: Some(wndproc),
        cls_extra: 0,
        wnd_extra: 0,
        instance: module,
        icon: std::ptr::null_mut(),
        cursor: std::ptr::null_mut(),
        background: std::ptr::null_mut(),
        menu: std::ptr::null(),
        name: class.as_ptr(),
    };
    unsafe {
        if RegisterClassW(&wc) == 0 {
            return Err("RegisterClassW failed".into());
        }
        let hwnd = CreateWindowExW(
            0,
            class.as_ptr(),
            class.as_ptr(),
            0,
            0,
            0,
            0,
            0,
            -3isize as Window,
            std::ptr::null_mut(),
            module,
            std::ptr::null(),
        );
        if hwnd.is_null() {
            UnregisterClassW(class.as_ptr(), module);
            return Err("CreateWindowExW failed".into());
        }
        let devices = [
            RawDevice {
                page: 1,
                usage: 6,
                flags: 0x100,
                target: hwnd,
            },
            RawDevice {
                page: 12,
                usage: 1,
                flags: 0x100,
                target: hwnd,
            },
        ];
        if RegisterRawInputDevices(devices.as_ptr(), 2, size_of::<RawDevice>() as u32) == 0 {
            DestroyWindow(hwnd);
            UnregisterClassW(class.as_ptr(), module);
            return Err("RegisterRawInputDevices failed".into());
        }
        let mut states = HashMap::new();
        let mut detector = Detector::default();
        let mut guard = F5Guard {
            hwnd,
            registered: false,
            started: None,
        };
        while !stop.load(Ordering::Relaxed) {
            let mut msg: Message = zeroed();
            while PeekMessageW(&mut msg, std::ptr::null_mut(), 0, 0, 1) != 0 {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
            EDGES.with(|q| {
                for (button, pressed) in q.borrow_mut().drain(..) {
                    edge(
                        &mut states,
                        &mut detector,
                        &mut guard,
                        &dir,
                        button,
                        pressed,
                    )
                }
            });
            guard.poll(&dir);
            timers(&mut states, &dir);
            thread::sleep(Duration::from_millis(15));
        }
        guard.release();
        let remove = [
            RawDevice {
                page: 1,
                usage: 6,
                flags: 1,
                target: std::ptr::null_mut(),
            },
            RawDevice {
                page: 12,
                usage: 1,
                flags: 1,
                target: std::ptr::null_mut(),
            },
        ];
        RegisterRawInputDevices(remove.as_ptr(), 2, size_of::<RawDevice>() as u32);
        DestroyWindow(hwnd);
        UnregisterClassW(class.as_ptr(), module);
    }
    Ok(())
}
#[cfg(test)]
mod tests {
    use super::*;
    fn scratch(name: &str) -> PathBuf {
        let p = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("target")
            .join(format!("keys-test-{}-{}", name, std::process::id()));
        fs::create_dir_all(&p).unwrap();
        p
    }
    #[test]
    fn detect_repeats_and_session_reset() {
        let dir = scratch("detect");
        let mut d = Detector::default();
        let until = unix_ms() + 60000;
        fs::write(dir.join("detect.json"), json!({"until":until}).to_string()).unwrap();
        assert_eq!(d.update(&dir, "mic", true), Some(true));
        assert_eq!(d.update(&dir, "mic", true), None);
        let k = read_json(&dir.join("last_key.json"));
        assert_eq!(k["seq"], 1);
        assert_eq!(k["counts"]["mic"], 1);
        assert_eq!(d.update(&dir, "mic", false), Some(true));
        assert_eq!(d.update(&dir, "mic", true), Some(true));
        assert_eq!(read_json(&dir.join("last_key.json"))["counts"]["mic"], 2);
        fs::write(
            dir.join("detect.json"),
            json!({"until":until+1}).to_string(),
        )
        .unwrap();
        assert_eq!(d.update(&dir, "mic", false), Some(true));
        assert_eq!(d.update(&dir, "home", true), Some(true));
        let k = read_json(&dir.join("last_key.json"));
        assert_eq!(k["seq"], 3);
        assert_eq!(k["counts"]["home"], 1);
        assert!(k["counts"].get("mic").is_none());
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn gestures_are_recorded_with_mapping_disabled_and_in_detection() {
        let dir = scratch("activity");
        fs::write(
            dir.join("detect.json"),
            json!({"until":unix_ms()+60000}).to_string(),
        )
        .unwrap();
        let mut detector = Detector::default();
        let mut guard = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        let mut states = HashMap::new();
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "home".into(),
            true,
        );
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "home".into(),
            false,
        );
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "home".into(),
            true,
        );
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "home".into(),
            false,
        );
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "mic".into(),
            true,
        );
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "mic".into(),
            true,
        );
        states.get_mut("mic").unwrap().started = Instant::now() - Duration::from_millis(600);
        timers(&mut states, &dir);
        edge(
            &mut states,
            &mut detector,
            &mut guard,
            &dir,
            "mic".into(),
            false,
        );
        let text = fs::read_to_string(dir.join("activity.jsonl")).unwrap();
        let rows: Vec<Value> = text
            .lines()
            .map(|x| serde_json::from_str(x).unwrap())
            .collect();
        assert_eq!(rows.len(), 2);
        assert_eq!(rows[0]["gesture"], "double_click");
        assert_eq!(rows[1]["gesture"], "long_press");
        assert!(rows
            .iter()
            .all(|r| r["result"].as_str().unwrap().contains("检测模式")));
        assert_eq!(read_json(&dir.join("last_key.json"))["counts"]["mic"], 1);
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn shortcut_symbols_and_media() {
        assert_eq!(
            keys(&json!({"kind":"key_combo","keys":["ctrl","+"]})),
            Some(vec![0xa2, 0xa0, 0xbb])
        );
        assert_eq!(
            keys(&json!({"kind":"key_combo","keys":["shift","?"]})),
            Some(vec![0xa0, 0xbf])
        );
        assert_eq!(
            keys(&json!({"kind":"key_combo","keys":["media_next"]})),
            Some(vec![0xb0])
        );
        assert!(keys(&json!({"kind":"key_combo","keys":["bad"]})).is_none());
    }
    #[test]
    fn activity_rotates_and_detection_never_registers_hotkey() {
        let dir = scratch("rotation");
        fs::write(
            dir.join("settings.json"),
            json!({"f5_guard":true}).to_string(),
        )
        .unwrap();
        let mut guard = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        assert_eq!(guard.press(&dir, true), "");
        assert!(!guard.registered);
        for _ in 0..450 {
            activity(
                &dir,
                "home",
                "single_click",
                "global",
                &json!({"kind":"disabled","keys":[]}),
                &"x".repeat(400),
            );
        }
        let text = fs::read_to_string(dir.join("activity.jsonl")).unwrap();
        assert!(text.len() <= 132000);
        assert!(text.lines().count() < 450);
        assert!(text
            .lines()
            .all(|l| serde_json::from_str::<Value>(l).is_ok()));
        fs::remove_dir_all(dir).unwrap();
    }
    fn rows(dir: &Path) -> Vec<Value> {
        fs::read_to_string(dir.join("activity.jsonl"))
            .unwrap_or_default()
            .lines()
            .map(|l| serde_json::from_str(l).unwrap())
            .collect()
    }
    #[test]
    fn immediate_taps_and_mic_do_not_wait_or_duplicate() {
        let dir = scratch("immediate");
        let mut d = Detector::default();
        let mut g = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        let mut states = HashMap::new();
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        assert_eq!(rows(&dir).len(), 1);
        assert_eq!(rows(&dir)[0]["gesture"], "single_click");
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        assert_eq!(rows(&dir).len(), 1);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        assert_eq!(rows(&dir).len(), 2);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        edge(&mut states, &mut d, &mut g, &dir, "mic".into(), true);
        assert_eq!(rows(&dir).len(), 3);
        assert_eq!(rows(&dir)[2]["action"]["kind"], "voice");
        edge(&mut states, &mut d, &mut g, &dir, "mic".into(), true);
        assert_eq!(rows(&dir).len(), 3);
        edge(&mut states, &mut d, &mut g, &dir, "mic".into(), false);
        assert_eq!(rows(&dir).len(), 3);
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn long_only_fires_on_release_or_long_threshold() {
        let dir = scratch("longonly");
        fs::write(
            dir.join("key_bindings.json"),
            json!({"secondary_bindings":{"home":{"long_press":{"kind":"open_codex"}}}}).to_string(),
        )
        .unwrap();
        let mut d = Detector::default();
        let mut g = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        let mut states = HashMap::new();
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        assert!(rows(&dir).is_empty());
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        assert_eq!(rows(&dir)[0]["gesture"], "single_click");
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        states.get_mut("home").unwrap().started = Instant::now() - Duration::from_millis(600);
        timers(&mut states, &dir);
        assert_eq!(rows(&dir)[1]["gesture"], "long_press");
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        assert_eq!(rows(&dir).len(), 2);
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn enable_remap_during_press_cannot_trigger_pending_mapping() {
        let dir = scratch("changed");
        fs::write(
            dir.join("settings.json"),
            json!({"remap":false}).to_string(),
        )
        .unwrap();
        fs::write(
            dir.join("key_bindings.json"),
            json!({"secondary_bindings":{"home":{"long_press":{"kind":"open_codex"}}}}).to_string(),
        )
        .unwrap();
        let mut d = Detector::default();
        let mut g = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        let mut states = HashMap::new();
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        fs::write(dir.join("settings.json"), json!({"remap":true}).to_string()).unwrap();
        states.get_mut("home").unwrap().started = Instant::now() - Duration::from_millis(600);
        timers(&mut states, &dir);
        assert_eq!(rows(&dir).len(), 1);
        assert!(rows(&dir)[0]["result"]
            .as_str()
            .unwrap()
            .contains("映射关闭"));
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn double_config_does_not_drop_fast_single_taps() {
        let dir = scratch("double");
        fs::write(
            dir.join("key_bindings.json"),
            json!({"secondary_bindings":{"home":{"double_click":{"kind":"open_cursor"}}}})
                .to_string(),
        )
        .unwrap();
        let mut d = Detector::default();
        let mut g = F5Guard {
            hwnd: std::ptr::null_mut(),
            registered: false,
            started: None,
        };
        let mut states = HashMap::new();
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        assert!(rows(&dir).is_empty());
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        assert_eq!(rows(&dir)[0]["gesture"], "double_click");
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), true);
        edge(&mut states, &mut d, &mut g, &dir, "home".into(), false);
        states.get_mut("home").unwrap().released =
            Some(Instant::now() - Duration::from_millis(301));
        timers(&mut states, &dir);
        assert_eq!(rows(&dir)[1]["gesture"], "single_click");
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn translated_remote_keys_reach_activity_without_sending_input() {
        let dir = scratch("translated");
        let mut d = Detector::default();
        let mut g = F5Guard { hwnd: std::ptr::null_mut(), registered: false, started: None };
        let mut states = HashMap::new();
        for (vk, name) in [(0x7c, "volume_up"), (0x7d, "volume_down"), (0x7e, "back")] {
            for down in [true, true, false] {
                let button = keyboard_button(vk, 0).unwrap();
                assert!(button.translated);
                assert_eq!(button.name, name);
                edge(&mut states, &mut d, &mut g, &dir, button, down);
            }
        }
        let events = rows(&dir);
        assert_eq!(events.len(), 3);
        assert_eq!(events[0]["action"]["kind"], "system_volume_up");
        assert_eq!(events[1]["action"]["kind"], "system_volume_down");
        assert_eq!(events[2]["action"]["kind"], "delete_backward");
        assert!(!keyboard_button(0xaf, 0).unwrap().translated);
        assert!(keyboard_button(0x84, 0).is_none());
        fs::remove_dir_all(dir).unwrap();
    }
    #[test]
    fn identifiers() {
        assert!(matches_device(r"\\?\BTHLEDEVICE#Dev_VID&012717_PID&32B8"));
        assert!(matches_device("HID#VID_2717&PID_32B8"));
        assert!(!matches_device("HID#VID_2717&PID_32B9"));
        assert!(!matches_device("HID#VID_1234&PID_32B8"));
        assert!(!matches_device("HID#VID_2717&PID_32B89"));
    }
    #[test]
    fn register_and_shutdown_without_input() {
        let stop = Arc::new(AtomicBool::new(true));
        assert!(run(stop).is_ok());
    }
    #[test]
    fn codex_and_chatgpt_are_distinct() {
        assert_eq!(
            profile_exe(
                r"C:\Program Files\WindowsApps\OpenAI.Codex_26.1209.5187.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe"
            ),
            "codex.exe"
        );
        assert_eq!(
            profile_exe(
                r"C:\Program Files\WindowsApps\OpenAI.ChatGPT_1_x64__2p2nqsd0c76g0\app\ChatGPT.exe"
            ),
            "chatgpt.exe"
        );
    }
    #[test]
    fn profile_disabled_by_default() {
        let d = json!({"schema_version":1,"profiles":[{"executables":["Codex.exe"]}]});
        assert!(profile(&d, "codex.exe").is_none());
    }
    #[test]
    fn no_duplicate() {
        assert!(native("up", "arrow_up"));
        assert!(native("ok", "return"));
        assert!(!native("up", "key_combo"));
    }
    #[test]
    fn profile_priority() {
        let b = json!({"bindings":{"home":{"kind":"show_desktop"}}});
        let d = json!({"schema_version":1,"enabled":true,"profiles":[{"executables":["Codex.exe"],"bindings":{"home":{"kind":"key_combo","keys":["tab"]}}}]});
        assert_eq!(
            action(&b, profile(&d, "codex.exe"), "home", "single_click")["kind"],
            "key_combo"
        );
        assert_eq!(
            action(&b, profile(&d, "other.exe"), "home", "single_click")["kind"],
            "show_desktop"
        );
    }
}
