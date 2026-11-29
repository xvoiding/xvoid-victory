use super::{
    A, B, DOWN, LEFT, LEFT_SHOULDER, LEFT_STICK, MENU, PadState, RIGHT, RIGHT_SHOULDER,
    RIGHT_STICK, UP, VIEW, X, Y,
};
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::{Duration, Instant};
use windows_sys::Win32::{
    Foundation::{HWND, POINT, RECT},
    UI::{Input::KeyboardAndMouse::GetAsyncKeyState, WindowsAndMessaging as wm},
};

const BUTTONS: &[(&str, u32)] = &[
    ("A", A),
    ("B", B),
    ("X", X),
    ("Y", Y),
    ("LB", LEFT_SHOULDER),
    ("RB", RIGHT_SHOULDER),
    ("LS", LEFT_STICK),
    ("RS", RIGHT_STICK),
    ("Menu", MENU),
    ("View", VIEW),
    ("DpadUp", UP),
    ("DpadDown", DOWN),
    ("DpadLeft", LEFT),
    ("DpadRight", RIGHT),
];
const AXES: [&str; 6] = ["LT", "RT", "MoveLeft", "MoveRight", "MoveDown", "MoveUp"];

struct Bindings {
    buttons: Vec<(u8, u32)>,
    axes: [Vec<u8>; 6],
    /// `Drive.<name>` lines. While driving they take the place of the keys of the same button or axis
    /// (the ones without such a line keep theirs): the title puts accelerating and braking on RT and LT,
    /// shooting and aiming on them too, so one mouse button cannot be both without knowing which.
    drive_buttons: Vec<(u8, u32)>,
    drive_axes: [Vec<u8>; 6],
    drive_replaces_buttons: u32,
    drive_replaces_axes: [bool; 6],
    /// `DriveToggle`: pressing one of these flips driving on or off by hand.
    toggle: Vec<u8>,
    sensitivity: f32,
}

/// The mod menu's trainer (ScriptHook VI, Xvoid's `xvoid_drive.hpp`) sets this variable to 1 while the player is in a
/// vehicle and to 0 outside it, in this process.
const DRIVING_ENV: &str = "XVOID_DRIVING";
/// `DriveToggle` flips what the trainer says (or, with no trainer, switches driving on and off): for a game without the mod menu, or when
/// it is wrong. It lasts until the trainer's own answer changes, so getting into or out of a car puts things right again.
static MANUAL_DRIVING: AtomicBool = AtomicBool::new(false);
static SCRIPTED_LAST: AtomicBool = AtomicBool::new(false);
static TOGGLE_HELD: AtomicBool = AtomicBool::new(false);
static DRIVING_SHOWN: AtomicBool = AtomicBool::new(false);

fn key(name: &str) -> Option<u8> {
    let name = name.trim().to_ascii_uppercase();
    if name.len() == 1 && name.as_bytes()[0].is_ascii_alphanumeric() {
        return Some(name.as_bytes()[0]);
    }
    if let Some(hex) = name.strip_prefix("0X") {
        return u8::from_str_radix(hex, 16)
            .ok()
            .filter(|v| *v > 0 && *v < 255);
    }
    Some(match name.as_str() {
        "MOUSE1" => 1,
        "MOUSE2" => 2,
        "MOUSE3" => 4,
        "MOUSE4" => 5,
        "MOUSE5" => 6,
        "BACKSPACE" => 8,
        "TAB" => 9,
        "ENTER" => 13,
        "SHIFT" => 16,
        "CTRL" => 17,
        "ALT" => 18,
        "ESC" => 27,
        "SPACE" => 32,
        "LEFT" => 37,
        "UP" => 38,
        "RIGHT" => 39,
        "DOWN" => 40,
        _ => return None,
    })
}

fn parse(file: &str) -> Result<Bindings, String> {
    let mut b = Bindings {
        buttons: Vec::new(),
        axes: Default::default(),
        drive_buttons: Vec::new(),
        drive_axes: Default::default(),
        drive_replaces_buttons: 0,
        drive_replaces_axes: [false; 6],
        toggle: Vec::new(),
        sensitivity: 0.045,
    };
    for (i, line) in file.lines().enumerate() {
        let line = line.split('#').next().unwrap_or("").trim();
        if line.is_empty() {
            continue;
        }
        let err = || format!("Invalid binding on line {}: {}", i + 1, line);
        let (out, input) = line.split_once('=').ok_or_else(err)?;
        let out = out.trim();
        if out.eq_ignore_ascii_case("Sensitivity") {
            b.sensitivity = input
                .trim()
                .parse::<f32>()
                .ok()
                .filter(|s| s.is_finite() && *s > 0.0)
                .ok_or_else(err)?;
            continue;
        }
        let keys = input
            .split(',')
            .map(|k| key(k).ok_or_else(err))
            .collect::<Result<Vec<_>, _>>()?;
        if out.eq_ignore_ascii_case("DriveToggle") {
            b.toggle.extend(keys);
            continue;
        }
        let (driving, out) = match out.get(..6) {
            Some(prefix) if prefix.eq_ignore_ascii_case("Drive.") => (true, &out[6..]),
            _ => (false, out),
        };
        if let Some((_, bit)) = BUTTONS
            .iter()
            .find(|(name, _)| name.eq_ignore_ascii_case(out))
        {
            if driving {
                b.drive_replaces_buttons |= *bit;
                b.drive_buttons.extend(keys.into_iter().map(|k| (k, *bit)));
            } else {
                b.buttons.extend(keys.into_iter().map(|k| (k, *bit)));
            }
        } else {
            let index = AXES
                .iter()
                .position(|s| s.eq_ignore_ascii_case(out))
                .ok_or_else(err)?;
            if driving {
                b.drive_replaces_axes[index] = true;
                b.drive_axes[index].extend(keys);
            } else {
                b.axes[index].extend(keys);
            }
        }
    }
    Ok(b)
}

fn load() -> Option<Bindings> {
    let file = std::env::var_os("VICTORY_MNK_BINDINGS")?;
    match std::fs::read_to_string(file)
        .map_err(|e| e.to_string())
        .and_then(|s| parse(&s))
    {
        Ok(b) => Some(b),
        Err(e) => {
            eprintln!("Mouse and keyboard disabled: {e}");
            None
        }
    }
}

/// The bindings, read again each time F1's KEY BINDINGS wrote the file
/// (`victory_gpu::MNK_BINDINGS_CHANGED`); a file that no longer reads keeps the last ones.
fn config() -> Option<Arc<Bindings>> {
    static CONFIG: Mutex<(u32, Option<Option<Arc<Bindings>>>)> = Mutex::new((0, None));
    let changed = victory_gpu::MNK_BINDINGS_CHANGED.load(Relaxed);
    let mut c = CONFIG.lock().unwrap_or_else(|e| e.into_inner());
    match &c.1 {
        None => *c = (changed, Some(load().map(Arc::new))),
        Some(Some(_)) if c.0 != changed => {
            c.0 = changed;
            if let Some(b) = load() {
                c.1 = Some(Some(Arc::new(b)));
            }
        }
        _ => {}
    }
    c.1.clone().flatten()
}

pub(crate) fn enabled() -> bool {
    config().is_some()
}

#[derive(Default)]
struct Mouse {
    window: usize,
    velocity: [f32; 2],
    stick: [f32; 2],
    last: Option<Instant>,
    last_motion: Option<Instant>,
    centered: bool,
    /// What the trainer last said (`XVOID_DRIVING`), read with the look samples.
    scripted_driving: bool,
}
fn mouse() -> std::sync::MutexGuard<'static, Mouse> {
    static STATE: OnceLock<Mutex<Mouse>> = OnceLock::new();
    STATE.get_or_init(Default::default).lock().unwrap()
}

// Sample cursor displacement on the input polling thread, independently of frame delivery.
fn recenter(hwnd: HWND) -> Option<[i32; 2]> {
    let mut rect = RECT::default();
    let mut cursor = POINT::default();
    unsafe {
        if wm::GetClientRect(hwnd, &mut rect) == 0 || rect.right <= 0 || rect.bottom <= 0 {
            return None;
        }
        let mut center = POINT {
            x: rect.right / 2,
            y: rect.bottom / 2,
        };
        if windows_sys::Win32::Graphics::Gdi::ClientToScreen(hwnd, &mut center) == 0
            || wm::GetCursorPos(&mut cursor) == 0
            || wm::GetForegroundWindow() != hwnd
        {
            return None;
        }
        let delta = [cursor.x - center.x, cursor.y - center.y];
        if delta != [0, 0] && wm::SetCursorPos(center.x, center.y) == 0 {
            return None;
        }
        Some(delta)
    }
}

impl Mouse {
    fn update_look(&mut self, delta: [i32; 2], now: Instant, elapsed: Duration, sensitivity: f32) {
        if delta != [0, 0] {
            self.last_motion = Some(now);
        }
        if self
            .last_motion
            .is_none_or(|t| now.duration_since(t) >= Duration::from_millis(40))
        {
            self.velocity = [0.0; 2];
            self.stick = [0.0; 2];
            return;
        }
        let seconds = elapsed.as_secs_f32();
        let weight = 1.0 - (-seconds / 0.020).exp();
        // Filter velocity before limiting it. Clamping bursts first loses motion at low FPS.
        for (v, d) in self
            .velocity
            .iter_mut()
            .zip([delta[0] as f32, -(delta[1] as f32)])
        {
            let target = d * sensitivity * 0.008 / seconds;
            *v += weight * (target - *v);
        }
        let length = self.velocity[0].hypot(self.velocity[1]);
        if length <= 0.001 {
            self.stick = [0.0; 2];
        } else {
            // Map small movements beyond the controller dead zone, retaining direction.
            let gain = (0.24 + 0.76 * length.min(1.0)) / length;
            self.stick = self.velocity.map(|v| v * gain);
        }
    }
}
pub(super) fn sample() -> Option<PadState> {
    let b = config()?;
    let mut m = mouse();
    // F1 open: the mouse is left free and no key reaches the game.
    if victory_gpu::SETTINGS_MENU_OPEN.load(Relaxed) {
        *m = Mouse::default();
        return Some(PadState::default());
    }
    let hwnd = unsafe { wm::GetForegroundWindow() };
    let mut pid = 0;
    unsafe { wm::GetWindowThreadProcessId(hwnd, &mut pid) };
    if hwnd.is_null() || pid != std::process::id() {
        *m = Mouse::default();
        return Some(PadState::default());
    }
    if m.window != hwnd as usize {
        *m = Mouse {
            window: hwnd as usize,
            ..Default::default()
        };
    }
    let now = Instant::now();
    let elapsed = m
        .last
        .map_or(Duration::from_millis(8), |last| now.duration_since(last));
    if elapsed >= Duration::from_millis(8) {
        let displacement = recenter(hwnd);
        let delta = if m.centered {
            displacement.unwrap_or_default()
        } else {
            [0, 0]
        };
        m.centered = displacement.is_some();
        m.update_look(delta, now, elapsed, b.sensitivity);
        m.scripted_driving = std::env::var_os(DRIVING_ENV).is_some_and(|v| v == "1");
        if SCRIPTED_LAST.swap(m.scripted_driving, Relaxed) != m.scripted_driving {
            MANUAL_DRIVING.store(false, Relaxed);
        }
        m.last = Some(now);
    }
    let held = |vk: u8| (unsafe { GetAsyncKeyState(vk.into()) }) < 0;
    let toggle_down = b.toggle.iter().copied().any(held);
    if toggle_down && !TOGGLE_HELD.swap(true, Relaxed) {
        MANUAL_DRIVING.fetch_xor(true, Relaxed);
    } else if !toggle_down {
        TOGGLE_HELD.store(false, Relaxed);
    }
    let manual = MANUAL_DRIVING.load(Relaxed);
    let driving = m.scripted_driving != manual;
    if DRIVING_SHOWN.swap(driving, Relaxed) != driving {
        let by = match (m.scripted_driving, manual) {
            (_, true) => "switched by hand",
            (true, false) => "the mod menu says the player is in a vehicle",
            (false, false) => "the mod menu says the player is on foot",
        };
        eprintln!("Driving keys {} ({by})", if driving { "on" } else { "off" });
    }
    let (buttons, axes) = pad(&b, driving, held);
    Some(PadState {
        buttons,
        left_trigger: axes[0],
        right_trigger: axes[1],
        left_x: axes[3] - axes[2],
        left_y: axes[5] - axes[4],
        right_x: m.stick[0],
        right_y: m.stick[1],
    })
}

/// The buttons and axes (as in `AXES`) the held keys press: on foot, the plain lines; driving, the plain ones
/// except where a `Drive.` line takes over.
fn pad(b: &Bindings, driving: bool, held: impl Fn(u8) -> bool) -> (u32, [f32; 6]) {
    let mut buttons = 0;
    for (vk, bit) in &b.buttons {
        if !(driving && b.drive_replaces_buttons & bit != 0) && held(*vk) {
            buttons |= bit;
        }
    }
    if driving {
        for (vk, bit) in &b.drive_buttons {
            if held(*vk) {
                buttons |= bit;
            }
        }
    }
    let axes = std::array::from_fn(|i| {
        let keys = if driving && b.drive_replaces_axes[i] { &b.drive_axes[i] } else { &b.axes[i] };
        u8::from(keys.iter().copied().any(&held)) as f32
    });
    (buttons, axes)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn continuous_motion_and_release() {
        let mut m = Mouse::default();
        let start = Instant::now();
        let dt = Duration::from_millis(8);
        m.update_look([1, 0], start, dt, 0.135);
        assert!(m.stick[0] > 0.24);
        for i in 1..12 {
            m.update_look([20, -20], start + dt * i, dt, 0.135);
        }
        assert!((m.stick[0] - m.stick[1]).abs() < 0.001);
        assert!((m.stick[0].hypot(m.stick[1]) - 1.0).abs() < 0.001);
        m.update_look([0, 0], start + dt * 12, dt, 0.135);
        assert!(m.stick[0] > 0.0);
        m.update_look([0, 0], start + dt * 17, dt, 0.135);
        assert_eq!(m.stick, [0.0; 2]);
    }

    #[test]
    fn shipped_profile_maps_triggers_and_vehicle() {
        let b = parse(include_str!("../../../../bindings.ini")).unwrap();
        assert_eq!(b.axes[1], [1]);
        assert_eq!(b.axes[0], [2]);
        assert!(b.buttons.contains(&(b'F', Y)));
    }

    fn keys(down: &[u8]) -> impl Fn(u8) -> bool + '_ {
        move |vk| down.contains(&vk)
    }

    #[test]
    fn driving_swaps_only_the_keys_that_have_a_drive_line() {
        let b = parse(
            "RT = Mouse1\nLT = Mouse2\nMoveUp = W\nMoveDown = S\nA = Space\nB = C\n\
             Drive.RT = W\nDrive.LT = S\nDriveToggle = G\n",
        )
        .unwrap();
        // on foot: the mouse shoots and aims, W and S walk
        let (_, axes) = pad(&b, false, keys(&[1, 2, b'W']));
        assert_eq!((axes[1], axes[0], axes[5]), (1.0, 1.0, 1.0));
        let (_, axes) = pad(&b, false, keys(&[b'W', b'S']));
        assert_eq!((axes[1], axes[0]), (0.0, 0.0));
        // driving: W accelerates and S brakes, the mouse buttons do neither; the other buttons are as they were
        let (buttons, axes) = pad(&b, true, keys(&[1, 2]));
        assert_eq!((axes[1], axes[0]), (0.0, 0.0));
        assert_eq!(buttons, 0);
        let (_, axes) = pad(&b, true, keys(&[b'W']));
        assert_eq!(axes[1], 1.0);
        let (_, axes) = pad(&b, true, keys(&[b'S']));
        assert_eq!(axes[0], 1.0);
        let (buttons, _) = pad(&b, true, keys(&[32, b'C']));
        assert_eq!(buttons, A | B);
        assert_eq!(b.toggle, [b'G']);
    }

    #[test]
    fn a_drive_line_can_take_over_a_button_too() {
        let b = parse("A = Space\nB = C\nDrive.A = H\n").unwrap();
        assert_eq!(pad(&b, false, keys(&[32])).0, A);
        assert_eq!(pad(&b, true, keys(&[32])).0, 0);
        assert_eq!(pad(&b, true, keys(&[b'H'])).0, A);
        assert_eq!(pad(&b, true, keys(&[b'C'])).0, B);
        assert!(parse("Drive.Bogus = W").is_err());
        assert!(parse("DriveToggle = NotAKey").is_err());
        assert!(parse("drive.rt = w\ndrivetoggle = g").is_ok());
    }

    #[test]
    fn shipped_profile_accelerates_and_brakes_on_w_and_s_when_driving() {
        let b = parse(include_str!("../../../../bindings.ini")).unwrap();
        // the mouse shoots and aims on foot
        assert_eq!(pad(&b, false, keys(&[1])).1[1], 1.0);
        assert_eq!(pad(&b, false, keys(&[2])).1[0], 1.0);
        // in a vehicle W is RT and S is LT, and the mouse is not
        assert_eq!(pad(&b, true, keys(&[b'W'])).1[1], 1.0);
        assert_eq!(pad(&b, true, keys(&[b'S'])).1[0], 1.0);
        assert_eq!(pad(&b, true, keys(&[1])).1[1], 0.0);
        assert_eq!(pad(&b, true, keys(&[2])).1[0], 0.0);
        // steering is still A and D, on the stick
        assert_eq!(pad(&b, true, keys(&[b'D'])).1[3], 1.0);
        // no key twice among the driving ones either
        let mut d: Vec<u8> = b.drive_buttons.iter().map(|(k, _)| *k).chain(b.drive_axes.iter().flatten().copied()).collect();
        d.sort_unstable();
        let n = d.len();
        d.dedup();
        assert_eq!(d.len(), n);
    }

    #[test]
    fn shipped_profile_runs_on_shift_and_crouches_on_c() {
        // GTA VI's Default scheme: a click of the left stick runs (again to sprint), B crouches, A jumps.
        let b = parse(include_str!("../../../../bindings.ini")).unwrap();
        assert!(b.buttons.contains(&(16, LEFT_STICK)));
        assert!(b.buttons.contains(&(b'C', B)));
        assert!(b.buttons.contains(&(32, A)));
        assert!(b.buttons.contains(&(b'E', X)));
        // no key is on two buttons, or the one press would do both
        let mut keys: Vec<u8> = b.buttons.iter().map(|(k, _)| *k).chain(b.axes.iter().flatten().copied()).collect();
        keys.sort_unstable();
        let n = keys.len();
        keys.dedup();
        assert_eq!(keys.len(), n);
        assert!(parse("RT=NotAKey").is_err());
    }
}
