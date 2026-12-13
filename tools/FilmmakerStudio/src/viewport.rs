//! Game viewport: a worker thread that finds the SCP:SL client window and keeps its newest frame.
//!
//! SCP:SL runs under Proton, i.e. on XWayland, so [`X11Capture`] reaches it in X11 and Wayland
//! sessions alike. The UI polls [`Viewport::take`] and only pays for frames it shows.

use std::{
    sync::{
        Arc,
        atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering},
    },
    thread,
    time::{Duration, Instant},
};

use meow_desktop::window_capture::{Error, Frame, WindowInfo, X11Capture};
use parking_lot::Mutex;

/// SCP:SL under Steam/Proton: `WM_CLASS` is `steam_app_<appid>`, the title `SCPSL`.
pub fn is_scpsl(w: &WindowInfo) -> bool {
    w.class == "steam_app_700330"
        || w.title == "SCPSL"
        || w.class.to_ascii_lowercase().contains("scpsl")
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub enum Source {
    /// Follow the SCP:SL client, re-finding it after restarts.
    #[default]
    Auto,
    Window {
        id: u32,
        title: String,
    },
}

#[derive(Clone, Debug, Default)]
pub struct Health {
    pub window: Option<WindowInfo>,
    pub error: Option<String>,
    pub fps: f32,
}

struct Shared {
    source: Mutex<Source>,
    /// Bumped on every source change so the worker looks the window up again.
    source_gen: AtomicU64,
    frame: Mutex<Option<Frame>>,
    seq: AtomicU64,
    health: Mutex<Health>,
    /// Frames are only grabbed while the viewport is on screen.
    active: AtomicBool,
    max_width: AtomicU32,
}

#[derive(Clone)]
pub struct Viewport {
    shared: Arc<Shared>,
}

const FPS: u64 = 30;

impl Viewport {
    pub fn spawn() -> Self {
        let shared = Arc::new(Shared {
            source: Mutex::new(Source::Auto),
            source_gen: AtomicU64::new(0),
            frame: Mutex::new(None),
            seq: AtomicU64::new(0),
            health: Mutex::new(Health::default()),
            active: AtomicBool::new(true),
            max_width: AtomicU32::new(1280),
        });
        let worker = shared.clone();
        thread::Builder::new()
            .name("viewport-capture".into())
            .spawn(move || run(worker))
            .expect("viewport thread");
        Self { shared }
    }

    pub fn set_source(&self, source: Source) {
        *self.shared.source.lock() = source;
        self.shared.source_gen.fetch_add(1, Ordering::Relaxed);
        self.shared.health.lock().window = None;
    }

    pub fn source(&self) -> Source {
        self.shared.source.lock().clone()
    }

    pub fn set_active(&self, active: bool) {
        self.shared.active.store(active, Ordering::Relaxed);
    }

    pub fn set_max_width(&self, w: u32) {
        self.shared
            .max_width
            .store(w.clamp(320, 2560), Ordering::Relaxed);
    }

    pub fn health(&self) -> Health {
        self.shared.health.lock().clone()
    }

    /// The newest frame if it is newer than `seen`.
    pub fn take(&self, seen: &mut u64) -> Option<Frame> {
        let seq = self.shared.seq.load(Ordering::Acquire);
        if seq == *seen {
            return None;
        }
        *seen = seq;
        self.shared.frame.lock().take()
    }
}

/// The X display to capture from: `$STUDIO_CAPTURE_DISPLAY` (for an editor running nested,
/// e.g. in Xephyr), else `$DISPLAY`.
fn connect() -> Result<X11Capture, Error> {
    X11Capture::connect_to(
        std::env::var("STUDIO_CAPTURE_DISPLAY")
            .ok()
            .filter(|d| !d.is_empty())
            .as_deref(),
    )
}

/// All visible windows, for the source picker.
pub fn list_windows() -> Result<Vec<WindowInfo>, String> {
    let cap = connect().map_err(|e| e.to_string())?;
    let mut list = cap.windows().map_err(|e| e.to_string())?;
    list.retain(|w| w.width >= 64 && w.height >= 64);
    Ok(list)
}

/// Raises and focuses the captured window so the game takes input.
pub fn activate(id: u32) -> Result<(), String> {
    connect()
        .and_then(|c| c.activate(id))
        .map_err(|e| e.to_string())
}

fn run(s: Arc<Shared>) {
    let mut cap: Option<X11Capture> = None;
    let mut target: Option<WindowInfo> = None;
    let mut last_lookup = Instant::now() - Duration::from_secs(10);
    let mut seen_gen = u64::MAX;
    let mut frames = 0u32;
    let mut fps_since = Instant::now();
    let period = Duration::from_millis(1000 / FPS);

    loop {
        let started = Instant::now();
        if !s.active.load(Ordering::Relaxed) {
            thread::sleep(Duration::from_millis(120));
            continue;
        }
        let Some(conn) = cap.as_ref() else {
            match connect() {
                Ok(c) => cap = Some(c),
                Err(e) => {
                    s.health.lock().error = Some(e.to_string());
                    thread::sleep(Duration::from_secs(2));
                }
            }
            continue;
        };

        let source = s.source.lock().clone();
        let generation = s.source_gen.load(Ordering::Relaxed);
        if generation != seen_gen
            || (target.is_none() && last_lookup.elapsed() > Duration::from_millis(1500))
        {
            seen_gen = generation;
            last_lookup = Instant::now();
            target = match &source {
                Source::Auto => conn.find(is_scpsl),
                Source::Window { id, .. } => conn.find(|w| w.id == *id),
            };
            let mut h = s.health.lock();
            h.window = target.clone();
            h.error = target.is_none().then(|| match source {
                Source::Auto => "SCP:SL window not found".to_string(),
                Source::Window { title, .. } => format!("'{title}' is not visible"),
            });
        }

        let Some(win) = target.clone() else {
            thread::sleep(Duration::from_millis(250));
            continue;
        };
        match conn.grab(win.id, s.max_width.load(Ordering::Relaxed)) {
            Ok(frame) => {
                *s.frame.lock() = Some(frame);
                s.seq.fetch_add(1, Ordering::Release);
                frames += 1;
            }
            Err(Error::Gone) => {
                target = None;
                let mut h = s.health.lock();
                h.window = None;
                h.error = Some("The game window is closed or minimized".into());
            }
            Err(Error::NoDisplay(e)) | Err(Error::Failed(e)) => {
                s.health.lock().error = Some(e);
                cap = None;
                target = None;
                thread::sleep(Duration::from_millis(500));
            }
        }
        if fps_since.elapsed() >= Duration::from_secs(1) {
            let mut h = s.health.lock();
            h.fps = frames as f32 / fps_since.elapsed().as_secs_f32();
            if frames > 0 {
                h.error = None;
            }
            frames = 0;
            fps_since = Instant::now();
        }
        if let Some(rest) = period.checked_sub(started.elapsed()) {
            thread::sleep(rest);
        }
    }
}
