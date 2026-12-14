use std::{thread, time::Duration};
use windows::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, MapVirtualKeyW, SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT,
    KEYBD_EVENT_FLAGS, KEYEVENTF_EXTENDEDKEY, KEYEVENTF_KEYUP, MAPVK_VK_TO_VSC, VIRTUAL_KEY,
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Mode {
    Hold,
    Toggle,
}

fn key(token: &str) -> Option<u16> {
    let token = token.trim().to_ascii_lowercase();
    let special = match token.as_str() {
        "backspace" => 0x08,
        "tab" => 0x09,
        "enter" => 0x0d,
        "shift" => 0x10,
        "ctrl" => 0x11,
        "alt" => 0x12,
        "lshift" | "left_shift" => 0xa0,
        "rshift" | "right_shift" => 0xa1,
        "lctrl" | "left_ctrl" => 0xa2,
        "rctrl" | "right_ctrl" => 0xa3,
        "lalt" | "left_alt" => 0xa4,
        "ralt" | "right_alt" => 0xa5,
        "win" | "lwin" | "left_win" => 0x5b,
        "rwin" | "right_win" => 0x5c,
        "escape" | "esc" => 0x1b,
        "space" => 0x20,
        "page_up" | "pageup" => 0x21,
        "page_down" | "pagedown" => 0x22,
        "end" => 0x23,
        "home" => 0x24,
        "left" => 0x25,
        "up" => 0x26,
        "right" => 0x27,
        "down" => 0x28,
        "insert" => 0x2d,
        "delete" => 0x2e,
        "volume_mute" => 0xad,
        "volume_down" => 0xae,
        "volume_up" => 0xaf,
        "apps" => 0x5d,
        "caps_lock" => 0x14,
        "num_lock" => 0x90,
        "scroll_lock" => 0x91,
        "print_screen" => 0x2c,
        "pause" => 0x13,
        "browser_back" => 0xa6,
        "browser_forward" => 0xa7,
        "media_next" => 0xb0,
        "media_previous" => 0xb1,
        "media_stop" => 0xb2,
        "media_play_pause" => 0xb3,
        "semicolon" => 0xba,
        "equals" => 0xbb,
        "comma" => 0xbc,
        "minus" => 0xbd,
        "period" => 0xbe,
        "slash" => 0xbf,
        "backtick" => 0xc0,
        "left_bracket" => 0xdb,
        "backslash" => 0xdc,
        "right_bracket" => 0xdd,
        "quote" => 0xde,
        "numpad_multiply" => 0x6a,
        "numpad_add" => 0x6b,
        "numpad_subtract" => 0x6d,
        "numpad_decimal" => 0x6e,
        "numpad_divide" => 0x6f,
        _ => {
            if token.len() == 1 && token.as_bytes()[0].is_ascii_alphanumeric() {
                return Some(token.as_bytes()[0].to_ascii_uppercase() as u16);
            }
            if let Some(f) = token.strip_prefix('f').and_then(|s| s.parse::<u16>().ok()) {
                if (1..=24).contains(&f) {
                    return Some(0x6f + f);
                }
            }
            if let Some(n) = token
                .strip_prefix("numpad")
                .and_then(|s| s.parse::<u16>().ok())
            {
                if n <= 9 {
                    return Some(0x60 + n);
                }
            }
            if token.len() == 5 && token.starts_with("vk_") {
                return u16::from_str_radix(&token[3..], 16).ok();
            }
            return None;
        }
    };
    Some(special)
}

fn modifier(vk: u16) -> bool {
    matches!(vk, 0x10..=0x12 | 0x5b..=0x5c | 0xa0..=0xa5)
}

fn parse(hotkey: &str, mode: &str) -> Result<(Vec<u16>, Mode), String> {
    let mode = match mode.trim().to_ascii_lowercase().as_str() {
        "hold" => Mode::Hold,
        "toggle" => Mode::Toggle,
        _ => return Err("Unsupported voice shortcut mode".into()),
    };
    let tokens: Vec<_> = hotkey.split('+').map(str::trim).collect();
    if tokens.is_empty() || tokens.iter().any(|x| x.is_empty()) {
        return Err("Shortcut is empty or malformed".into());
    }
    let mut keys = Vec::new();
    for token in tokens {
        let vk = key(token).ok_or_else(|| format!("Unknown shortcut key: {token}"))?;
        if keys.contains(&vk) {
            return Err("Shortcut contains a duplicate key".into());
        }
        keys.push(vk);
    }
    if keys.iter().filter(|vk| !modifier(**vk)).count() > 1 {
        return Err("Shortcut can contain at most one non-modifier key".into());
    }
    if let Some(index) = keys.iter().position(|vk| !modifier(*vk)) {
        let trigger = keys.remove(index);
        keys.push(trigger);
    }
    Ok((keys, mode))
}

fn event(vk: u16, up: bool) -> INPUT {
    let extended = matches!(vk, 0xa3 | 0xa5 | 0x5b | 0x5c | 0x21..=0x28 | 0x2d | 0x2e | 0x6f | 0xad..=0xb3 | 0xa6 | 0xa7);
    let mut flags = KEYBD_EVENT_FLAGS(0);
    if extended {
        flags |= KEYEVENTF_EXTENDEDKEY;
    }
    if up {
        flags |= KEYEVENTF_KEYUP;
    }
    INPUT {
        r#type: INPUT_KEYBOARD,
        Anonymous: INPUT_0 {
            ki: KEYBDINPUT {
                wVk: VIRTUAL_KEY(vk),
                wScan: unsafe { MapVirtualKeyW(vk as u32, MAPVK_VK_TO_VSC) as u16 },
                dwFlags: flags,
                ..Default::default()
            },
        },
    }
}

fn send(vk: u16, up: bool) -> Result<(), String> {
    let event = event(vk, up);
    if unsafe { SendInput(&[event], std::mem::size_of::<INPUT>() as i32) } != 1 {
        return Err(format!("Could not send shortcut key {vk:#x}"));
    }
    Ok(())
}

fn down(vk: u16) -> bool {
    unsafe { GetAsyncKeyState(vk as i32) < 0 }
}

fn press_with<D, S, W>(keys: &[u16], mut is_down: D, mut send_key: S, mut wait: W) -> Result<Vec<u16>, String>
where
    D: FnMut(u16) -> bool,
    S: FnMut(u16, bool) -> Result<(), String>,
    W: FnMut(Duration),
{
    if keys.iter().any(|vk| is_down(*vk)) {
        return Err("A shortcut key is already held; try again after releasing it".into());
    }
    wait(Duration::from_millis(50));
    let mut pressed = Vec::new();
    for &vk in keys {
        if is_down(vk) {
            for &sent in pressed.iter().rev() { let _ = send_key(sent, true); }
            return Err("A shortcut key became held while starting".into());
        }
        if let Err(e) = send_key(vk, false) {
            for &sent in pressed.iter().rev() { let _ = send_key(sent, true); }
            return Err(e);
        }
        pressed.push(vk);
        wait(Duration::from_millis(40));
    }
    Ok(pressed)
}

fn press(keys: &[u16]) -> Result<Vec<u16>, String> {
    press_with(keys, down, send, thread::sleep)
}

fn release(keys: &[u16]) {
    for &vk in keys.iter().rev() {
        let _ = send(vk, true);
    }
}

fn tap(keys: &[u16]) -> Result<(), String> {
    let pressed = press(keys)?;
    thread::sleep(Duration::from_millis(70));
    release(&pressed);
    Ok(())
}

pub struct Hold {
    keys: Vec<u16>,
    mode: Mode,
}

impl Hold {
    pub fn start(hotkey: &str, mode: &str) -> Result<Self, String> {
        let (keys, mode) = parse(hotkey, mode)?;
        let keys = if mode == Mode::Hold {
            press(&keys)?
        } else {
            tap(&keys)?;
            keys
        };
        Ok(Self { keys, mode })
    }
}

impl Drop for Hold {
    fn drop(&mut self) {
        if self.mode == Mode::Hold {
            release(&self.keys);
        } else {
            let _ = tap(&self.keys);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_old_hotkeys_and_rejects_invalid() {
        assert_eq!(parse("lctrl+lalt", "hold").unwrap().0, [0xa2, 0xa4]);
        assert_eq!(
            parse("left_ctrl+right_alt", "toggle").unwrap().0,
            [0xa2, 0xa5]
        );
        assert_eq!(parse("win+h", "toggle").unwrap().0, [0x5b, 0x48]);
        assert_eq!(parse("h+win", "toggle").unwrap().0, [0x5b, 0x48]);
        assert_eq!(parse("ctrl+f24", "hold").unwrap().0, [0x11, 0x87]);
        assert_eq!(parse("vk_a5", "hold").unwrap().0, [0xa5]);
        assert!(parse("ctrl+ctrl", "hold").is_err());
        assert!(parse("ctrl+unknown", "hold").is_err());
        assert!(parse("ctrl+a+b", "hold").is_err());
        assert!(parse("ctrl+", "hold").is_err());
        assert!(parse("ctrl+a", "other").is_err());
    }

    #[test]
    fn flags_are_correct_without_sending_keys() {
        let right_alt = event(0xa5, true);
        let plain_a = event(0x41, false);
        unsafe {
            assert_eq!(
                right_alt.Anonymous.ki.dwFlags,
                KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP
            );
            assert_eq!(plain_a.Anonymous.ki.dwFlags, KEYBD_EVENT_FLAGS(0));
        }
    }
    #[test]
    fn refuses_held_physical_key_without_sending_releases() {
        use std::cell::RefCell;
        let events=RefCell::new(Vec::new());
        let result=press_with(&[0xa2,0xa4], |vk|vk==0xa4, |vk,up|{events.borrow_mut().push((vk,up));Ok(())}, |_|{});
        assert!(result.is_err());
        assert!(events.borrow().is_empty());
    }

    #[test]
    fn only_releases_own_key_if_other_key_becomes_held() {
        use std::cell::{Cell,RefCell};
        let events=RefCell::new(Vec::new());let checks=Cell::new(0);
        let result=press_with(&[0xa2,0xa4], |vk|{let n=checks.get();checks.set(n+1);vk==0xa4 && n>=3}, |vk,up|{events.borrow_mut().push((vk,up));Ok(())}, |_|{});
        assert!(result.is_err());
        assert_eq!(*events.borrow(),vec![(0xa2,false),(0xa2,true)]);
    }

    #[test]
    fn matches_wetype_pacing_without_touching_f5() {
        use std::cell::RefCell;
        let events=RefCell::new(Vec::new());let delays=RefCell::new(Vec::new());
        let result=press_with(&[0xa2,0xa4], |_|false, |vk,up|{events.borrow_mut().push((vk,up));Ok(())}, |d|delays.borrow_mut().push(d.as_millis()));
        assert_eq!(result.unwrap(),[0xa2,0xa4]);
        assert_eq!(*events.borrow(),vec![(0xa2,false),(0xa4,false)]);
        assert_eq!(*delays.borrow(),vec![50,40,40]);
    }

}
