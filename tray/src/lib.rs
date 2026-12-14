use std::cell::RefCell;
use std::os::windows::ffi::OsStrExt;
use std::process::Command;
use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc,
};
use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, POINT, WPARAM};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Shell::{
    Shell_NotifyIconW, NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NOTIFYICONDATAW,
};
use windows::Win32::UI::WindowsAndMessaging::{
    AppendMenuW, CreatePopupMenu, CreateWindowExW, DefWindowProcW, DestroyIcon, DestroyMenu,
    DestroyWindow, DispatchMessageW, GetCursorPos, GetMessageW, KillTimer, LoadImageW,
    PostMessageW, PostQuitMessage, RegisterClassW, RegisterWindowMessageW, SetForegroundWindow,
    SetTimer, TrackPopupMenu, TranslateMessage, HICON, IMAGE_ICON, LR_LOADFROMFILE, MF_STRING, MSG,
    TPM_RETURNCMD, WINDOW_EX_STYLE, WM_APP, WM_DESTROY, WM_LBUTTONUP, WM_NULL, WM_RBUTTONUP,
    WM_TIMER, WNDCLASSW, WS_OVERLAPPED,
};

const CALLBACK: u32 = WM_APP + 1;
const TIMER: usize = 1;

struct State {
    stop: Arc<AtomicBool>,
    icon: HICON,
    taskbar_created: u32,
}

thread_local! {
    static STATE: RefCell<Option<State>> = const { RefCell::new(None) };
}

fn open_settings() {
    if let Ok(path) = std::env::current_exe() {
        let _ = Command::new(path.with_file_name("MiRemote.exe")).spawn();
    }
}

unsafe fn icon_data(hwnd: HWND, icon: HICON) -> NOTIFYICONDATAW {
    let mut data = NOTIFYICONDATAW {
        cbSize: std::mem::size_of::<NOTIFYICONDATAW>() as u32,
        hWnd: hwnd,
        uID: 1,
        uFlags: NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage: CALLBACK,
        hIcon: icon,
        ..Default::default()
    };
    for (target, value) in data.szTip.iter_mut().zip("小米遥控器".encode_utf16()) {
        *target = value;
    }
    data
}

unsafe extern "system" fn window_proc(
    hwnd: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if message == CALLBACK {
        match lparam.0 as u32 {
            WM_LBUTTONUP => open_settings(),
            WM_RBUTTONUP => {
                if let Ok(menu) = CreatePopupMenu() {
                    let _ = AppendMenuW(menu, MF_STRING, 1, w!("打开设置"));
                    let _ = AppendMenuW(menu, MF_STRING, 2, w!("退出程序"));
                    let mut point = POINT::default();
                    if GetCursorPos(&mut point).is_ok() {
                        let _ = SetForegroundWindow(hwnd);
                        let command =
                            TrackPopupMenu(menu, TPM_RETURNCMD, point.x, point.y, None, hwnd, None)
                                .0;
                        let _ = PostMessageW(Some(hwnd), WM_NULL, WPARAM(0), LPARAM(0));
                        match command {
                            1 => open_settings(),
                            2 => STATE.with(|s| {
                                if let Some(state) = s.borrow().as_ref() {
                                    state.stop.store(true, Ordering::SeqCst);
                                }
                            }),
                            _ => {}
                        }
                    }
                    let _ = DestroyMenu(menu);
                }
            }
            _ => {}
        }
        return LRESULT(0);
    }
    if message == WM_TIMER && wparam.0 == TIMER {
        let stopped = STATE.with(|s| {
            s.borrow()
                .as_ref()
                .is_some_and(|state| state.stop.load(Ordering::SeqCst))
        });
        if stopped {
            let _ = DestroyWindow(hwnd);
        }
        return LRESULT(0);
    }
    if message == WM_DESTROY {
        let _ = KillTimer(Some(hwnd), TIMER);
        STATE.with(|s| {
            if let Some(state) = s.borrow_mut().take() {
                let data = icon_data(hwnd, state.icon);
                let _ = Shell_NotifyIconW(NIM_DELETE, &data);
                let _ = DestroyIcon(state.icon);
            }
        });
        PostQuitMessage(0);
        return LRESULT(0);
    }
    STATE.with(|s| {
        if let Some(state) = s.borrow().as_ref() {
            if message == state.taskbar_created {
                let data = icon_data(hwnd, state.icon);
                let _ = Shell_NotifyIconW(NIM_ADD, &data);
            }
        }
    });
    DefWindowProcW(hwnd, message, wparam, lparam)
}

/// Run on a dedicated thread. The loop exits after `stop` becomes true.
pub fn run(stop: Arc<AtomicBool>) -> Result<(), String> {
    unsafe {
        let instance = HINSTANCE(GetModuleHandleW(None).map_err(|e| e.to_string())?.0);
        let class = w!("MiRemoteTrayWindow");
        let window_class = WNDCLASSW {
            hInstance: instance,
            lpszClassName: class,
            lpfnWndProc: Some(window_proc),
            ..Default::default()
        };
        if RegisterClassW(&window_class) == 0 {
            return Err("Failed to register tray window class".into());
        }
        let icon_path = std::env::current_exe()
            .map_err(|e| e.to_string())?
            .with_file_name("MiRemote.ico");
        let wide: Vec<u16> = icon_path.as_os_str().encode_wide().chain(Some(0)).collect();
        let icon = HICON(
            LoadImageW(
                None,
                PCWSTR(wide.as_ptr()),
                IMAGE_ICON,
                0,
                0,
                LR_LOADFROMFILE,
            )
            .map_err(|e| format!("Cannot load MiRemote.ico: {e}"))?
            .0,
        );
        let taskbar_created = RegisterWindowMessageW(w!("TaskbarCreated"));
        if taskbar_created == 0 {
            let _ = DestroyIcon(icon);
            return Err("Failed to register Explorer restart message".into());
        }
        let hwnd = match CreateWindowExW(
            WINDOW_EX_STYLE(0),
            class,
            w!("小米遥控器"),
            WS_OVERLAPPED,
            0,
            0,
            0,
            0,
            None,
            None,
            Some(instance),
            None,
        ) {
            Ok(hwnd) => hwnd,
            Err(error) => {
                let _ = DestroyIcon(icon);
                return Err(error.to_string());
            }
        };
        STATE.with(|s| {
            *s.borrow_mut() = Some(State {
                stop,
                icon,
                taskbar_created,
            })
        });
        let data = icon_data(hwnd, icon);
        if !Shell_NotifyIconW(NIM_ADD, &data).as_bool() {
            let _ = DestroyWindow(hwnd);
            return Err("Failed to add notification icon".into());
        }
        if SetTimer(Some(hwnd), TIMER, 250, None) == 0 {
            let _ = DestroyWindow(hwnd);
            return Err("Failed to create tray stop timer".into());
        }
        let mut msg = MSG::default();
        loop {
            let result = GetMessageW(&mut msg, None, 0, 0).0;
            if result == -1 {
                let _ = DestroyWindow(hwnd);
                return Err("Tray message loop failed".into());
            }
            if result == 0 {
                break;
            }
            let _ = TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        Ok(())
    }
}
