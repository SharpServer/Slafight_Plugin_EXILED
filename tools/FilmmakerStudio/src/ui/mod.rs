//! The Studio window: scenes sidebar, game viewport, transport + timeline, inspector.

mod inspector;
mod timeline;
mod viewport_panel;

use std::{
    cell::Cell,
    collections::HashMap,
    rc::Rc,
    sync::Arc,
    time::{Duration, Instant},
};

use gpui_kit::base::Selectable as _;
use gpui_kit::component::{
    Sizable as _, WindowExt as _, button::ButtonVariants as _, h_flex, v_flex,
};
use gpui_kit::prelude::*;
use gpui_kit::*;
use meow_desktop::{build_info, keep_above, window_capture::WindowInfo};
use meow_ui::{prelude::*, theme};

use crate::{
    api::{Api, Capture, Catalog, CheckReport, SaveError, Status, Waveform},
    history::History,
    model::{
        ActionPin, Actor, AudioCue, Blend, Euler, GameEvent, LightKey, LightTrack, PathSample,
        RoomLight, RoomRef, Scene, TransformKey, Vec3, evaluate, fmt_time, simplify_path,
        yaw_toward,
    },
    prefs::Prefs,
    selection::Sel,
    viewport::Viewport,
};
use inspector::Inspector;

pub const APP_ID: &str = "slafight-filmmaker-studio";
const STATUS_EVERY: Duration = Duration::from_millis(500);
/// Status polls while playing, so the playhead follows the game closely.
const STATUS_PLAYING: Duration = Duration::from_millis(200);
/// Snap steps the toolbar cycles through, in seconds.
pub const SNAP_STEPS: [f32; 6] = [0.01, 0.05, 0.1, 0.25, 0.5, 1.];
/// How close (in pixels) a dragged item or the playhead jumps onto another item.
const MAGNET_PX: f32 = 6.;
/// Characters a scene (file) name cannot contain.
const BAD_NAME_CHARS: &[char] = &['/', '\\', ':', '*', '?', '"', '<', '>', '|'];
/// A panel that scrolled less than this ago keeps the wheel scrolling it, instead of changing a
/// number or a length that slides under the pointer.
const WHEEL_LATCH: Duration = Duration::from_millis(350);
/// Wheel travel per adjustment step: one notch arrives as 3 lines on X11 and Wayland.
const LINES_PER_STEP: f32 = 3.;
const PX_PER_STEP: f32 = 24.;

/// The wheel's step multiplier: Shift ×10, Ctrl or Alt ×0.1.
pub fn wheel_scale(m: &Modifiers) -> f32 {
    if m.shift {
        10.
    } else if m.control || m.alt {
        0.1
    } else {
        1.
    }
}

/// A path recording: armed until the viewer moves, then rolling with the scene.
#[derive(Clone, Debug)]
pub struct Rec {
    pub actor: String,
    pub rolling: bool,
}

/// A pointer drag in progress, tracked on the root so it keeps going outside the source element.
#[derive(Clone, Debug)]
pub enum Drag {
    /// Moving the playhead (ruler or empty lane).
    Seek,
    Box {
        x0: f32,
        y0: f32,
        x: f32,
        y: f32,
    },
    /// Moving a key / pin / cue in time.
    Item {
        sel: Sel,
        start_x: f32,
        start_t: f32,
        start_scroll: f32,
        moved: bool,
        originals: Vec<(Sel, f32)>,
    },
    /// Resizing the viewport / timeline split.
    Split {
        start_y: f32,
        start_h: f32,
    },
}

/// A clip's waveform as loaded from the bridge.
#[derive(Clone)]
pub enum Wave {
    Loading,
    Ready(Waveform),
    Failed,
}

/// The pending second click of a two-step action.
#[derive(Clone, Debug, PartialEq)]
pub enum Confirm {
    DeleteSel(Sel),
    DeleteScene,
    RemoveTime(f32, f32),
    /// Open this scene and drop unsaved changes.
    Discard(String),
    /// Save over another scene that already has this name.
    Overwrite(String),
    SaveConflict(String),
}

type BoxRows = Rc<std::cell::RefCell<HashMap<String, (f32, f32, Vec<Sel>)>>>;

pub struct StudioView {
    pub prefs: Prefs,
    pub api: Api,

    // Bridge state.
    pub status: Option<Status>,
    pub online: bool,
    pub bridge_error: Option<String>,
    pub revision: Option<String>,
    pub check: Option<CheckReport>,
    pub catalog: Catalog,
    pub catalog_gen: u64,
    pub scenes: Vec<String>,
    pub lobby: Option<String>,
    pub template_picker: Option<Vec<String>>,

    // The open scene.
    pub scene: Scene,
    /// The scene as last loaded or saved; `None` for a scene that was never saved.
    pub saved: Option<Scene>,
    pub history: History,
    pub sel: Sel,
    pub extras: std::collections::HashSet<Sel>,
    pub clipboard: Option<crate::selection::Clipboard>,
    pub time_amount: f32,
    pub confirm: Option<Confirm>,
    pub busy: Option<&'static str>,

    // Transport.
    pub time: f32,
    pub playing: bool,
    play_clock: Option<(Instant, f32)>,

    // Timeline view.
    pub scroll_x: f32,
    /// Lane area in window coordinates: (left, width).
    pub lanes: Rc<Cell<(f32, f32)>>,
    pub drag: Option<Drag>,
    pub box_rows: BoxRows,
    pub tracks_origin: Rc<Cell<(f32, f32)>>,

    // Live sync with the game.
    scrub_busy: bool,
    scrub_again: bool,
    pub live_error: Option<String>,
    /// Bumped on every change to the scene; the bridge has `synced_rev` (seeks then send only the time).
    live_rev: u64,
    synced_rev: Option<u64>,
    /// Typing an exact playhead time in the transport bar.
    pub time_edit: Option<(Entity<gpui_kit::component::input::InputState>, Subscription)>,
    pub waves: HashMap<String, Wave>,
    polls: u32,
    /// Unspent wheel travel, in steps (touchpads send fractions of one).
    wheel_acc: f32,
    /// When a panel last scrolled (see `WHEEL_LATCH`).
    scrolled_at: Option<Instant>,
    /// The actor K / C / H / R act on; `None`: the camera. Follows the selection.
    pub armed: Option<String>,
    /// A path recording in progress.
    pub rec: Option<Rec>,

    pub insp: Inspector,
    pub actions_cache: HashMap<String, Vec<String>>,
    pub fetching_actions: Option<String>,

    // Game viewport.
    pub viewport: Viewport,
    pub frame: Option<Arc<RenderImage>>,
    frame_seen: u64,
    pub frame_size: (u32, u32),
    /// Viewport image area size in window pixels.
    pub vp_size: Rc<Cell<(f32, f32)>>,
    pub windows: Option<Vec<WindowInfo>>,

    focus: FocusHandle,
    _subs: Vec<Subscription>,
}

impl StudioView {
    fn selection_room<'a>(&'a self, sel: &Sel) -> Option<(&'a str, &'a str)> {
        let s = &self.scene;
        match sel {
            Sel::CameraKey(u) => s
                .camera_keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.room.as_str(), k.room_ref.as_str())),
            Sel::ActorKey(a, u) => s
                .actor(a)?
                .keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.room.as_str(), k.room_ref.as_str())),
            Sel::LightKey(a, u) => s
                .light(a)?
                .keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.room.as_str(), k.room_ref.as_str())),
            Sel::Event(u) => s
                .events
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.room.as_str(), k.room_ref.as_str())),
            Sel::Audio(u) => s
                .audio
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.room.as_str(), k.room_ref.as_str())),
            _ => None,
        }
    }
    fn ref_status(&self, id: &str) -> Option<&str> {
        if id.is_empty() {
            return None;
        }
        self.check
            .as_ref()?
            .refs
            .iter()
            .find(|r| r.id == id)
            .map(|r| r.status.as_str())
    }
    fn ref_color(&self, p: &Palette, id: &str) -> Option<Hsla> {
        match self.ref_status(id)? {
            "exact" | "matched" => Some(p.green),
            "approximate" | "substitute" | "anchor" => Some(p.amber),
            "skipped" => Some(p.red),
            _ => None,
        }
    }
    fn issue_color(&self, p: &Palette, sel: &Sel) -> Option<Hsla> {
        let (_, id) = self.selection_room(sel)?;
        match self.ref_status(id)? {
            "skipped" => Some(p.red),
            "approximate" | "substitute" | "anchor" => Some(p.amber),
            _ => None,
        }
    }
    fn room_usage(&self, id: &str) -> usize {
        self.scene
            .camera_keys
            .iter()
            .filter(|k| k.room_ref == id)
            .count()
            + self
                .scene
                .actors
                .iter()
                .flat_map(|a| &a.keys)
                .filter(|k| k.room_ref == id)
                .count()
            + self
                .scene
                .lights
                .iter()
                .flat_map(|a| &a.keys)
                .filter(|k| k.room_ref == id)
                .count()
            + self
                .scene
                .events
                .iter()
                .filter(|k| k.room_ref == id)
                .count()
            + self.scene.audio.iter().filter(|k| k.room_ref == id).count()
    }

    pub fn new(prefs: Prefs, window: &mut Window, cx: &mut Context<Self>) -> Self {
        let api = Api::new(&prefs.server, &prefs.token, &prefs.token_file);
        let focus = cx.focus_handle();
        window.focus(&focus, cx);

        let subs = vec![cx.observe_window_appearance(window, |this, window, cx| {
            if this.prefs.theme == ThemeChoice::System {
                theme::apply(ThemeChoice::System, Some(window), cx);
                cx.notify();
            }
        })];

        // Bridge status: viewer pose, players, playback position.
        cx.spawn_in(window, async move |this, cx| {
            let mut every = STATUS_EVERY;
            loop {
                cx.background_executor().timer(every).await;
                let Ok((api, playing)) = this.update(cx, |this, _| {
                    (this.api.clone(), this.playing || this.rec.is_some())
                }) else {
                    break;
                };
                every = if playing {
                    STATUS_PLAYING
                } else {
                    STATUS_EVERY
                };
                let result = cx
                    .background_executor()
                    .spawn(async move { api.status() })
                    .await;
                if this
                    .update_in(cx, |this, window, cx| this.on_status(result, window, cx))
                    .is_err()
                {
                    break;
                }
            }
        })
        .detach();

        // Viewport frames (~30 fps while visible).
        cx.spawn_in(window, async move |this, cx| {
            loop {
                cx.background_executor()
                    .timer(Duration::from_millis(33))
                    .await;
                if this
                    .update_in(cx, |this, window, cx| this.pump_frame(window, cx))
                    .is_err()
                {
                    break;
                }
            }
        })
        .detach();

        let viewport = Viewport::spawn();
        viewport.set_active(prefs.viewport);

        let mut view = Self {
            api,
            status: None,
            online: false,
            bridge_error: None,
            revision: None,
            check: None,
            catalog: Catalog::default(),
            catalog_gen: 0,
            scenes: Vec::new(),
            lobby: None,
            template_picker: None,
            scene: Scene::new("NewScene"),
            saved: None,
            history: History::default(),
            sel: Sel::None,
            extras: Default::default(),
            clipboard: None,
            time_amount: 1.,
            confirm: None,
            busy: None,
            time: 0.,
            playing: false,
            play_clock: None,
            wheel_acc: 0.,
            scrolled_at: None,
            armed: None,
            rec: None,
            scroll_x: 0.,
            lanes: Rc::new(Cell::new((0., 600.))),
            drag: None,
            box_rows: Default::default(),
            tracks_origin: Default::default(),
            scrub_busy: false,
            scrub_again: false,
            live_error: None,
            live_rev: 1,
            synced_rev: None,
            time_edit: None,
            waves: HashMap::new(),
            polls: 0,
            insp: Inspector::default(),
            actions_cache: HashMap::new(),
            fetching_actions: None,
            viewport,
            frame: None,
            frame_seen: 0,
            frame_size: (0, 0),
            vp_size: Rc::new(Cell::new((960., 540.))),
            windows: None,
            focus,
            _subs: subs,
            prefs,
        };
        view.refresh_catalog(true, window, cx);
        if view.prefs.pinned {
            // The compositor needs the window mapped before it can be kept above.
            cx.spawn_in(window, async move |this, cx| {
                cx.background_executor()
                    .timer(Duration::from_millis(700))
                    .await;
                let _ = this.update_in(cx, |this, window, cx| this.apply_pin(window, cx));
            })
            .detach();
        }
        view
    }

    // ── helpers ────────────────────────────────────────────────────────────────────────────

    /// Runs `job` on a background thread with the API client, then `done` on the UI thread.
    pub fn run<T: Send + 'static>(
        &mut self,
        window: &mut Window,
        cx: &mut Context<Self>,
        job: impl FnOnce(Api) -> T + Send + 'static,
        done: impl FnOnce(&mut Self, T, &mut Window, &mut Context<Self>) + 'static,
    ) {
        let api = self.api.clone();
        let task = cx.background_executor().spawn(async move { job(api) });
        cx.spawn_in(window, async move |this, cx| {
            let out = task.await;
            let _ = this.update_in(cx, |this, window, cx| {
                done(this, out, window, cx);
                cx.notify();
            });
        })
        .detach();
    }

    pub fn toast(&self, msg: impl Into<SharedString>, window: &mut Window, cx: &mut App) {
        let msg: SharedString = msg.into();
        window.push_notification(msg.to_string(), cx);
    }

    pub fn copy(&self, text: String, what: &str, window: &mut Window, cx: &mut App) {
        cx.write_to_clipboard(ClipboardItem::new_string(text));
        window.push_notification(format!("{what} copied"), cx);
    }

    pub fn save_prefs(&self) {
        self.prefs.save();
    }

    pub fn dirty(&self) -> bool {
        self.saved.as_ref() != Some(&self.scene)
    }

    pub fn snap(&self, t: f32, free: bool) -> f32 {
        let t = t.max(0.);
        let step = self.snap_step();
        if self.prefs.snap && !free {
            (t / step).round() * step
        } else {
            (t * 1000.).round() / 1000.
        }
    }

    pub fn note_scroll(&mut self) {
        self.scrolled_at = Some(Instant::now());
    }

    /// Whole steps the wheel moved a value by (up is positive), or `None` while a panel is
    /// being scrolled. Sideways movement (Shift) counts too.
    pub fn wheel_steps(&mut self, ev: &ScrollEvent) -> Option<f32> {
        if self.scrolled_at.is_some_and(|t| t.elapsed() < WHEEL_LATCH) {
            return None;
        }
        let ((x, y), unit) = match ev.delta {
            ScrollDelta::Lines(d) => ((d.x, d.y), LINES_PER_STEP),
            ScrollDelta::Pixels(d) => ((d.x.as_f32(), d.y.as_f32()), PX_PER_STEP),
        };
        self.wheel_acc += if y.abs() >= x.abs() { y } else { x } / unit;
        let steps = self.wheel_acc.trunc();
        self.wheel_acc -= steps;
        Some(steps)
    }

    /// The playhead as an item time: exact to the millisecond, never pulled onto the grid (the
    /// playhead already sits where it was put, snapped or not).
    pub fn here(&self) -> f32 {
        (self.time.max(0.) * 1000.).round() / 1000.
    }

    pub fn snap_step(&self) -> f32 {
        if self.prefs.snap_step > 0. {
            self.prefs.snap_step
        } else {
            0.1
        }
    }

    /// `t` pulled onto the nearest item (or the playhead) within a few pixels, if any.
    pub fn magnet(&self, t: f32, exclude: Option<&Sel>, with_playhead: bool) -> Option<f32> {
        let reach = MAGNET_PX / self.prefs.zoom;
        let own = exclude.and_then(|s| s.time(&self.scene));
        let mut times = self.scene.item_times();
        if let Some(own) = own
            && let Some(i) = times.iter().position(|x| (x - own).abs() < 1e-4)
        {
            times.remove(i);
        }
        if with_playhead {
            times.push(self.time);
        }
        times
            .into_iter()
            .filter(|c| (c - t).abs() <= reach)
            .min_by(|a, b| (a - t).abs().total_cmp(&(b - t).abs()))
    }

    /// Where a drag at raw time `t` lands: magnet first, then the grid; Alt drags freely.
    pub fn drop_time(&self, t: f32, exclude: Option<&Sel>, with_playhead: bool, free: bool) -> f32 {
        if free {
            return self.snap(t, true);
        }
        self.magnet(t, exclude, with_playhead)
            .unwrap_or_else(|| self.snap(t, false))
    }

    /// Marks the scene as changed for live sync.
    fn bump(&mut self) {
        self.live_rev += 1;
    }

    /// Focus back on the window root so shortcuts work (and Ctrl+C reaches selections).
    pub fn focus_root(&self, window: &mut Window, cx: &mut App) {
        window.focus(&self.focus, cx);
    }

    // ── bridge ─────────────────────────────────────────────────────────────────────────────

    fn on_status(
        &mut self,
        result: Result<Status, String>,
        _window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        match result {
            Ok(st) => {
                let was_offline = !self.online;
                self.online = true;
                self.bridge_error = None;
                if let Some(lobby) = st.active_lobby_animation.clone() {
                    self.lobby = Some(lobby);
                }
                if self.playing {
                    if !st.preview_playing
                        && self
                            .play_clock
                            .is_some_and(|(at, _)| at.elapsed() > Duration::from_millis(900))
                    {
                        self.playing = false;
                        self.play_clock = None;
                    } else if st.preview_playing
                        && (st.preview_time - self.clock_time()).abs() > 0.12
                    {
                        self.play_clock = Some((Instant::now(), st.preview_time));
                    }
                }
                if let Some(rec) = &mut self.rec {
                    match st.recording.as_str() {
                        "recording" if !rec.rolling => {
                            rec.rolling = true;
                            self.playing = true;
                            self.play_clock = Some((Instant::now(), st.preview_time));
                        }
                        // The scene reached its end (or the viewer left): collect what was recorded.
                        "done" => self.stop_record(_window, cx),
                        "idle" => {
                            self.rec = None;
                            self.stop_local();
                        }
                        _ => {}
                    }
                }
                self.status = Some(st);
                self.polls = self.polls.wrapping_add(1);
                if was_offline && self.catalog_gen == 0 {
                    self.refresh_catalog_bg(cx);
                } else if was_offline || self.polls.is_multiple_of(20) {
                    self.refresh_scene_list(cx);
                }
                if was_offline {
                    self.run_check_bg(cx);
                }
            }
            Err(e) => {
                self.online = false;
                self.synced_rev = None;
                self.bridge_error = Some(e);
                if self.playing {
                    self.playing = false;
                    self.play_clock = None;
                }
            }
        }
        cx.notify();
    }

    /// Loads the catalog and scene list; on startup also reopens the last scene.
    fn refresh_catalog(&mut self, reopen: bool, window: &mut Window, cx: &mut Context<Self>) {
        self.run(
            window,
            cx,
            |api| (api.catalog(), api.scenes()),
            move |this, (cat, list), window, cx| {
                if let Ok(cat) = cat {
                    this.catalog = cat;
                    this.catalog_gen += 1;
                }
                if let Ok(list) = list {
                    this.scenes = list.scenes;
                    this.lobby = list.active_lobby.or(this.lobby.take());
                    if reopen
                        && let Some(last) = this.prefs.last_scene.clone()
                        && this.scenes.contains(&last)
                    {
                        this.open_scene(last, window, cx);
                    } else if this.saved.is_none()
                        && this.scene.item_count() == 0
                        && this.scenes.contains(&this.scene.name)
                    {
                        // The untouched starter scene must not shadow a saved one.
                        this.scene.name = this.unique_scene_name();
                        this.insp.mark_stale();
                    }
                }
            },
        );
    }

    fn refresh_catalog_bg(&mut self, cx: &mut Context<Self>) {
        let api = self.api.clone();
        let task = cx
            .background_executor()
            .spawn(async move { (api.catalog(), api.scenes()) });
        cx.spawn(async move |this, cx| {
            let (cat, list) = task.await;
            let _ = this.update(cx, |this, cx| {
                if let Ok(cat) = cat {
                    this.catalog = cat;
                    this.catalog_gen += 1;
                }
                if let Ok(list) = list {
                    this.scenes = list.scenes;
                    this.lobby = list.active_lobby.or(this.lobby.take());
                }
                cx.notify();
            });
        })
        .detach();
    }

    pub fn check_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.run_check(window, cx);
    }

    fn run_check_bg(&mut self, cx: &mut Context<Self>) {
        let api = self.api.clone();
        let scene = self.scene.clone();
        let task = cx
            .background_executor()
            .spawn(async move { api.check(&scene) });
        cx.spawn(async move |this, cx| {
            if let Ok(report) = task.await {
                let _ = this.update_in(cx, |this, window, cx| {
                    if let Some(summary) = this.accept_check(report) {
                        this.toast(summary, window, cx);
                    }
                    cx.notify();
                });
            }
        })
        .detach();
    }

    fn run_check(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let scene = self.scene.clone();
        self.run(
            window,
            cx,
            move |api| api.check(&scene),
            |this, r, window, cx| match r {
                Ok(report) => {
                    if let Some(summary) = this.accept_check(report) {
                        this.toast(summary, window, cx);
                    }
                }
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    fn accept_check(&mut self, report: CheckReport) -> Option<String> {
        let issues = report
            .refs
            .iter()
            .filter(|r| {
                matches!(
                    r.status.as_str(),
                    "approximate" | "substitute" | "anchor" | "skipped"
                )
            })
            .count()
            + report.missing_clips.len()
            + report.unknown_items.len()
            + report.unknown_roles.len();
        let summary = (issues > 0).then(|| {
            format!("Scene check: {issues} issue(s) across rooms, clips, items, or roles")
        });
        self.check = Some(report);
        summary
    }

    pub fn show_templates(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.run(
            window,
            cx,
            |api| api.templates(),
            |this, r, window, cx| match r {
                Ok(names) => {
                    this.template_picker = Some(names);
                    cx.notify();
                }
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn open_template(&mut self, name: String, window: &mut Window, cx: &mut Context<Self>) {
        self.template_picker = None;
        self.run(
            window,
            cx,
            move |api| api.template(&name),
            move |this, r, window, cx| match r {
                Ok(mut scene) => {
                    let suggested = scene.name.clone();
                    let unique = if this.scenes.contains(&suggested) {
                        this.unique_scene_name()
                    } else {
                        suggested
                    };
                    scene.name = unique;
                    scene.normalize();
                    this.stop_local();
                    this.scene = scene;
                    this.saved = None;
                    this.revision = None;
                    this.history.clear();
                    this.sel = Sel::None;
                    this.extras.clear();
                    this.time = 0.;
                    this.bump();
                    this.push_live(cx);
                    this.toast("Scene created from template", window, cx);
                }
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn save_as_template(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let name = self.scene.name.clone();
        let scene = self.scene.clone();
        self.run(
            window,
            cx,
            move |api| api.save_template(&name, &scene),
            |this, r, window, cx| match r {
                Ok(()) => this.toast("Template saved", window, cx),
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn import_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let receiver = cx.prompt_for_paths(PathPromptOptions {
            files: true,
            directories: false,
            multiple: false,
            prompt: Some("Import scene bundle".into()),
        });
        cx.spawn_in(window, async move |this, cx| {
            let selected = receiver.await;
            let Ok(Ok(Some(paths))) = selected else {
                return;
            };
            let Some(path) = paths.into_iter().next() else {
                return;
            };
            let bytes = match std::fs::read(&path) {
                Ok(b) => b,
                Err(e) => {
                    let _ = this
                        .update_in(cx, |this, window, cx| this.toast(e.to_string(), window, cx));
                    return;
                }
            };
            let name = path
                .file_stem()
                .and_then(|s| s.to_str())
                .unwrap_or("ImportedScene")
                .to_string();
            let _ = this.update_in(cx, |this, window, cx| {
                this.run(
                    window,
                    cx,
                    move |api| {
                        let report = api.import(&name, &bytes)?;
                        if !report.ok {
                            return Err(report.error.unwrap_or_else(|| "Import failed".into()));
                        }
                        api.load(&report.name)
                    },
                    move |this, r, window, cx| match r {
                        Ok((mut scene, revision)) => {
                            scene.normalize();
                            this.scene = scene.clone();
                            this.saved = Some(scene);
                            this.revision = Some(revision);
                            this.history.clear();
                            this.sel = Sel::None;
                            this.extras.clear();
                            this.time = 0.;
                            this.prefs.last_scene = Some(this.scene.name.clone());
                            this.save_prefs();
                            this.run_check(window, cx);
                            this.toast("Scene imported", window, cx);
                        }
                        Err(e) => this.toast(e, window, cx),
                    },
                );
            });
        })
        .detach();
    }

    pub fn export_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let name = self.scene.name.clone();
        let dir = std::env::current_dir().unwrap_or_default();
        let receiver = cx.prompt_for_new_path(&dir, Some(&format!("{name}.zip")));
        cx.spawn_in(window, async move |this, cx| {
            let path = match receiver.await {
                Ok(Ok(Some(p))) => p,
                _ => return,
            };
            let export_name = name.clone();
            let task = this.update(cx, |this, cx| {
                let api = this.api.clone();
                cx.background_executor()
                    .spawn(async move { api.export(&export_name) })
            });
            let Ok(task) = task else { return };
            let bytes = match task.await {
                Ok(b) => b,
                Err(e) => {
                    let _ = this.update_in(cx, |this, window, cx| this.toast(e, window, cx));
                    return;
                }
            };
            if let Err(e) = std::fs::write(&path, bytes) {
                let _ =
                    this.update_in(cx, |this, window, cx| this.toast(e.to_string(), window, cx));
            } else {
                let _ = this.update_in(cx, |this, window, cx| {
                    this.toast("Scene exported", window, cx)
                });
            }
        })
        .detach();
    }

    pub fn resolve_save_conflict(
        &mut self,
        action: &str,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let Some(Confirm::SaveConflict(revision)) = self.confirm.clone() else {
            return;
        };
        self.confirm = None;
        match action {
            "overwrite" => {
                let mut scene = self.scene.clone();
                scene.prune_room_refs();
                self.run(
                    window,
                    cx,
                    move |api| {
                        api.save(&scene, Some(&revision), true)
                            .map_err(|e| match e {
                                SaveError::Conflict(r) => format!("Conflict:{r}"),
                                SaveError::Other(e) => e,
                            })
                    },
                    move |this, r, window, cx| match r {
                        Ok(rev) => {
                            this.revision = Some(rev);
                            this.saved = Some(this.scene.clone());
                            this.toast("Scene overwritten", window, cx);
                            this.run_check(window, cx);
                        }
                        Err(e) => this.toast(e, window, cx),
                    },
                );
            }
            "copy" => self.duplicate_scene(window, cx),
            "reload" => {
                if let Some(name) = self.saved.as_ref().map(|s| s.name.clone()) {
                    self.open_scene(name, window, cx)
                }
            }
            _ => (),
        }
        let _ = window;
        cx.notify();
    }

    /// Re-reads the saved scene names (another editor or `slc cs` may have changed them).
    pub fn refresh_scene_list(&mut self, cx: &mut Context<Self>) {
        let api = self.api.clone();
        let task = cx.background_executor().spawn(async move { api.scenes() });
        cx.spawn(async move |this, cx| {
            if let Ok(list) = task.await {
                let _ = this.update(cx, |this, cx| {
                    if this.scenes != list.scenes || this.lobby != list.active_lobby {
                        this.scenes = list.scenes;
                        this.lobby = list.active_lobby.or(this.lobby.take());
                        cx.notify();
                    }
                });
            }
        })
        .detach();
    }

    pub fn set_server(&mut self, url: String, window: &mut Window, cx: &mut Context<Self>) {
        let url = if url.trim().is_empty() {
            crate::api::DEFAULT_SERVER.to_string()
        } else {
            url.trim().to_string()
        };
        self.prefs.server = url.clone();
        self.save_prefs();
        self.api = Api::new(&url, &self.prefs.token, &self.prefs.token_file);
        self.online = false;
        self.catalog_gen = 0;
        self.refresh_catalog(false, window, cx);
        self.toast(format!("Connecting to {url}"), window, cx);
    }

    // ── scenes ─────────────────────────────────────────────────────────────────────────────

    pub fn request_open(&mut self, name: String, window: &mut Window, cx: &mut Context<Self>) {
        if name == self.scene.name && self.saved.is_some() {
            return;
        }
        if self.dirty() && self.confirm != Some(Confirm::Discard(name.clone())) {
            self.confirm = Some(Confirm::Discard(name));
            cx.notify();
            return;
        }
        self.confirm = None;
        self.open_scene(name, window, cx);
    }

    pub fn open_scene(&mut self, name: String, window: &mut Window, cx: &mut Context<Self>) {
        self.busy = Some("Opening…");
        let n = name.clone();
        self.run(
            window,
            cx,
            move |api| api.load(&n),
            move |this, r, window, cx| {
                this.busy = None;
                match r {
                    Ok((mut scene, revision)) => {
                        scene.normalize();
                        this.stop_local();
                        this.scene = scene.clone();
                        this.saved = Some(scene);
                        this.revision = Some(revision);
                        this.history.clear();
                        this.sel = Sel::None;
                        this.extras.clear();
                        this.time = 0.;
                        this.scroll_x = 0.;
                        this.prefs.last_scene = Some(name);
                        this.save_prefs();
                        this.bump();
                        this.push_live(cx);
                        this.run_check(window, cx);
                    }
                    Err(e) => this.toast(e, window, cx),
                }
            },
        );
    }

    /// `Scene_N` with the first N no saved scene uses.
    fn unique_scene_name(&self) -> String {
        let mut n = self.scenes.len() + 1;
        loop {
            let candidate = format!("Scene_{n}");
            if !self.scenes.contains(&candidate) && candidate != self.scene.name {
                return candidate;
            }
            n += 1;
        }
    }

    pub fn new_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let name = self.unique_scene_name();
        self.stop_local();
        self.scene = Scene::new(&name);
        self.scene.normalize();
        self.saved = None;
        self.revision = None;
        self.history.clear();
        self.sel = Sel::None;
        self.extras.clear();
        self.confirm = None;
        self.time = 0.;
        self.scroll_x = 0.;
        self.bump();
        self.toast(format!("New scene {name} — save with Ctrl+S"), window, cx);
        cx.notify();
    }

    /// The file the open scene was loaded from or last saved as, when it differs from its name.
    pub fn pending_rename(&self) -> Option<String> {
        self.saved
            .as_ref()
            .map(|s| s.name.clone())
            .filter(|old| *old != self.scene.name)
    }

    /// Checks a scene name the way the plugin does (a plain file name).
    pub fn name_error(name: &str) -> Option<&'static str> {
        let n = name.trim();
        if n.is_empty() {
            Some("Give the scene a name")
        } else if n.contains("..") || n.contains(BAD_NAME_CHARS) || n.chars().any(char::is_control)
        {
            Some("Use a plain file name (no / \\ : * ? \" < > |)")
        } else {
            None
        }
    }

    /// Saves; a changed name renames the file (`keep_old`: save a copy under the new name instead).
    pub fn save_with(
        &mut self,
        then_lobby: bool,
        keep_old: bool,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        if self.busy.is_some() {
            return;
        }
        if let Some(e) = Self::name_error(&self.scene.name) {
            self.toast(e, window, cx);
            return;
        }
        if self.status.as_ref().is_some_and(|s| s.protocol > 3) {
            self.toast(
                "Update Studio before saving scenes from this plugin",
                window,
                cx,
            );
            return;
        }
        // Never replace another scene's file without asking (new scenes, copies, renames).
        let target = self.scene.name.trim().to_string();
        let own_file = self.saved.as_ref().is_some_and(|s| s.name == target);
        if !own_file && self.scenes.contains(&target) {
            if self.pending_rename().is_some() && !keep_old {
                self.toast(
                    format!("{target} already exists — pick another name"),
                    window,
                    cx,
                );
                return;
            }
            if self.confirm != Some(Confirm::Overwrite(target.clone())) {
                self.confirm = Some(Confirm::Overwrite(target.clone()));
                self.toast(
                    format!("{target} already exists — save again to overwrite it"),
                    window,
                    cx,
                );
                cx.notify();
                return;
            }
        }
        self.confirm = None;
        self.busy = Some("Saving…");
        self.scene.name = self.scene.name.trim().to_string();
        self.scene.normalize();
        self.scene.format_version = 3;
        self.scene.prune_room_refs();
        let scene = self.scene.clone();
        let rename_from = if keep_old {
            None
        } else {
            self.pending_rename()
        };
        // A rename rewrites the file (its name changes); the bridge returns the new revision for the save after it.
        let base_revision = if keep_old {
            None
        } else {
            self.revision.clone()
        };
        let renaming = rename_from.clone();
        self.run(
            window,
            cx,
            move |api| {
                // The bridge renames atomically and moves the lobby setting along with the file.
                let mut base_revision = base_revision;
                if let Some(old) = &rename_from {
                    base_revision = Some(api.rename(old, &scene.name)?);
                }
                let revision = match api.save(&scene, base_revision.as_deref(), false) {
                    Ok(revision) => revision,
                    Err(SaveError::Conflict(revision)) => {
                        return Err(format!("CONFLICT:{revision}"));
                    }
                    Err(SaveError::Other(error)) => return Err(error),
                };
                let lobby = if then_lobby {
                    api.set_lobby(&scene.name).map(Some)?
                } else {
                    None
                };
                Ok::<_, String>((lobby, rename_from, revision))
            },
            move |this, r, window, cx| {
                this.busy = None;
                match r {
                    Ok((lobby_msg, renamed, revision)) => {
                        this.saved = Some(this.scene.clone());
                        this.revision = Some(revision);
                        if let Some(old) = &renamed {
                            this.scenes.retain(|s| s != old);
                            if this.lobby.as_deref() == Some(old.as_str()) {
                                this.lobby = Some(this.scene.name.clone());
                            }
                        }
                        if !this.scenes.contains(&this.scene.name) {
                            this.scenes.push(this.scene.name.clone());
                            this.scenes.sort_by_key(|s| s.to_lowercase());
                        }
                        this.prefs.last_scene = Some(this.scene.name.clone());
                        this.save_prefs();
                        if lobby_msg.is_some() {
                            this.lobby = Some(this.scene.name.clone());
                            this.toast("Saved and set as the lobby animation", window, cx);
                        } else if let Some(old) = renamed {
                            this.toast(format!("Renamed {old} → {}", this.scene.name), window, cx);
                        } else {
                            this.toast("Scene saved", window, cx);
                        }
                        this.run_check(window, cx);
                    }
                    Err(e) if e.starts_with("CONFLICT:") => {
                        // The rename already happened; later saves must not rename again.
                        if let (Some(old), Some(saved)) = (&renaming, this.saved.as_mut()) {
                            saved.name = this.scene.name.clone();
                            this.scenes.retain(|s| s != old);
                            if !this.scenes.contains(&this.scene.name) {
                                this.scenes.push(this.scene.name.clone());
                            }
                        }
                        this.confirm = Some(Confirm::SaveConflict(
                            e.trim_start_matches("CONFLICT:").to_string(),
                        ));
                        this.toast(
                            "Scene changed on disk — choose Overwrite, Save as copy, or Reload",
                            window,
                            cx,
                        );
                    }
                    Err(e) => this.toast(e, window, cx),
                }
            },
        );
        cx.notify();
    }

    pub fn save(&mut self, then_lobby: bool, window: &mut Window, cx: &mut Context<Self>) {
        self.save_with(then_lobby, false, window, cx);
    }

    /// Saves the open scene under a new unused name and switches to the copy.
    pub fn duplicate_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let base = format!("{}_copy", self.scene.name.trim());
        let mut name = base.clone();
        let mut n = 2;
        while self.scenes.contains(&name) {
            name = format!("{base}{n}");
            n += 1;
        }
        // The copy starts as a new file; the original stays as it was saved.
        self.saved = None;
        self.scene.name = name;
        self.bump();
        self.save_with(false, true, window, cx);
    }

    pub fn delete_scene(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if self.confirm != Some(Confirm::DeleteScene) {
            self.confirm = Some(Confirm::DeleteScene);
            cx.notify();
            return;
        }
        self.confirm = None;
        let name = self
            .saved
            .as_ref()
            .map(|s| s.name.clone())
            .unwrap_or_else(|| self.scene.name.clone());
        if self.saved.is_none() {
            self.new_scene(window, cx);
            return;
        }
        self.run(
            window,
            cx,
            move |api| api.delete(&name).map(|_| name),
            |this, r, window, cx| match r {
                Ok(name) => {
                    this.scenes.retain(|s| *s != name);
                    this.new_scene(window, cx);
                    this.toast(format!("{name} deleted"), window, cx);
                }
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    // ── editing ────────────────────────────────────────────────────────────────────────────

    /// Applies `f` as one undoable edit; `tag` merges consecutive edits of the same field.
    pub fn edit(
        &mut self,
        tag: Option<&str>,
        cx: &mut Context<Self>,
        f: impl FnOnce(&mut Scene) -> bool,
    ) -> bool {
        let before = self.scene.clone();
        if !f(&mut self.scene) {
            return false;
        }
        self.scene.normalize();
        if self.scene == before {
            return false;
        }
        self.history.record(&before, tag);
        if !self.sel.exists(&self.scene) {
            self.sel = Sel::None;
        }
        self.extras.retain(|s| s.exists(&self.scene));
        self.insp.mark_stale();
        self.bump();
        self.push_live(cx);
        cx.notify();
        true
    }

    pub fn selected(&self, item: &Sel) -> bool {
        self.sel == *item || self.extras.contains(item)
    }
    pub fn selected_items(&self) -> Vec<Sel> {
        let mut v: Vec<_> = self
            .extras
            .iter()
            .filter(|s| s.exists(&self.scene))
            .cloned()
            .collect();
        if self.sel.is_item() && self.sel.exists(&self.scene) {
            v.push(self.sel.clone());
        }
        v
    }
    pub fn set_group(&mut self, mut items: Vec<Sel>, cx: &mut Context<Self>) {
        let primary = items.pop().unwrap_or(Sel::None);
        self.select(primary, cx);
        self.extras = items.into_iter().collect();
        self.confirm = None;
        cx.notify();
    }
    pub fn select(&mut self, sel: Sel, cx: &mut Context<Self>) {
        self.extras.clear();
        match &sel {
            Sel::CameraKey(_) => self.armed = None,
            Sel::Actor(a) | Sel::ActorKey(a, _) | Sel::ActorAction(a, _) => {
                self.armed = Some(a.clone())
            }
            _ => {}
        }
        if self.sel != sel {
            self.sel = sel;
            if !matches!(self.confirm, Some(Confirm::Discard(_))) {
                self.confirm = None;
            }
            cx.notify();
        }
    }

    pub fn undo(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if let Some(prev) = self.history.undo(&self.scene) {
            self.replace_scene(prev, cx);
        } else {
            self.toast("Nothing to undo", window, cx);
        }
    }

    pub fn redo(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if let Some(next) = self.history.redo(&self.scene) {
            self.replace_scene(next, cx);
        } else {
            self.toast("Nothing to redo", window, cx);
        }
    }

    fn replace_scene(&mut self, scene: Scene, cx: &mut Context<Self>) {
        self.scene = scene;
        if !self.sel.exists(&self.scene) {
            self.sel = Sel::None;
        }
        self.extras.retain(|s| s.exists(&self.scene));
        self.insp.mark_stale();
        self.bump();
        self.push_live(cx);
        cx.notify();
    }

    pub fn delete_selected(&mut self, two_step: bool, window: &mut Window, cx: &mut Context<Self>) {
        let sel = self.sel.clone();
        if sel == Sel::None {
            return;
        }
        if two_step && self.confirm != Some(Confirm::DeleteSel(sel.clone())) {
            self.confirm = Some(Confirm::DeleteSel(sel));
            cx.notify();
            return;
        }
        self.confirm = None;
        let mut items = self.selected_items();
        if items.is_empty() {
            items.push(sel);
        }
        if self.edit(None, cx, |s| {
            let mut changed = false;
            for item in &items {
                changed |= item.delete(s);
            }
            changed
        }) {
            self.select(Sel::None, cx);
            self.toast("Selection deleted", window, cx);
        }
    }

    pub fn duplicate_selected(&mut self, cx: &mut Context<Self>) {
        let items = self.selected_items();
        if items.is_empty() {
            let sel = self.sel.clone();
            let mut copy = None;
            let t = self.here();
            if self.edit(None, cx, |s| {
                copy = sel.duplicate_at(s, t);
                copy.is_some()
            }) && let Some(c) = copy
            {
                self.select(c, cx);
            }
            return;
        }
        if let Some(clip) = crate::selection::Clipboard::copy(&self.scene, &items) {
            let mut copies = Vec::new();
            let t = self.here();
            if self.edit(None, cx, |s| {
                copies = clip.paste(s, t).0;
                !copies.is_empty()
            }) {
                self.set_group(copies, cx);
            }
        }
    }
    pub fn nudge_selected(&mut self, delta: f32, cx: &mut Context<Self>) {
        let items = self.selected_items();
        if items.is_empty() {
            return;
        }
        let t = self.sel.time(&self.scene).unwrap_or(0.);
        let mut moved = 0.;
        self.edit(None, cx, |s| {
            moved = crate::selection::move_group(s, &items, delta);
            moved != 0.
        });
        self.seek(t + moved, cx);
    }
    pub fn move_selected_to_playhead(&mut self, cx: &mut Context<Self>) {
        let items = self.selected_items();
        let earliest = items
            .iter()
            .filter_map(|i| i.time(&self.scene))
            .fold(f32::INFINITY, f32::min);
        if earliest.is_finite() {
            let d = self.time - earliest;
            self.edit(None, cx, |s| {
                crate::selection::move_group(s, &items, d) != 0.
            });
        }
    }

    /// Jumps the playhead to the previous (`dir < 0`) or next item on any track.
    pub fn jump(&mut self, dir: i32, cx: &mut Context<Self>) {
        let times = self.scene.item_times();
        let t = self.time;
        let target = if dir < 0 {
            times
                .into_iter()
                .rev()
                .find(|x| *x < t - 1e-3)
                .unwrap_or(0.)
        } else {
            times
                .into_iter()
                .find(|x| *x > t + 1e-3)
                .unwrap_or(self.scene.duration)
        };
        self.seek(target, cx);
    }

    // ── capture & add ─────────────────────────────────────────────────────────────────────

    /// Captures the viewer's pose (relative to its room) and hands it to `then`. With `aim`, the
    /// pose is a person standing on the floor the viewer looks at, facing the viewer.
    pub fn capture_then(
        &mut self,
        aim: bool,
        window: &mut Window,
        cx: &mut Context<Self>,
        then: impl FnOnce(&mut Self, Capture, &mut Window, &mut Context<Self>) + 'static,
    ) {
        let anchor = self.scene.anchor_room.clone();
        self.run(window, cx, move |api| api.capture(&anchor, aim), move |this, r, window, cx| match r {
            Ok(c) => {
                if c.room_ref.is_none() && !c.room_unique && !c.current_room.is_empty() {
                    let fallback = if c.anchor_resolved { format!("the anchor room {}", this.scene.anchor_room) } else { "world coordinates".to_string() };
                    this.toast(
                        format!("{} exists more than once in a map — saved relative to {fallback}, so it may move with the seed", c.current_room),
                        window,
                        cx,
                    );
                }
                then(this, c, window, cx)
            }
            Err(e) => this.toast(e, window, cx),
        });
    }

    /// Selects the key already at `t` instead of adding one there, with a note on how to change it.
    fn key_taken(
        &mut self,
        sel: Option<Sel>,
        t: f32,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) -> bool {
        let Some(sel) = sel else { return false };
        self.select(sel, cx);
        self.toast(
            format!(
                "A key is already at {} — selected it. P moves it to the game, C cuts away from it",
                fmt_time(t)
            ),
            window,
            cx,
        );
        true
    }

    /// Adds a camera key from the game camera at the playhead. Keys are never replaced: a cut on
    /// top of a key goes after it (the shot arrives there, then cuts); a smooth key there would
    /// only be a jump, so the existing key is selected instead.
    pub fn add_camera_key(&mut self, blend: Blend, window: &mut Window, cx: &mut Context<Self>) {
        let t = self.here();
        let taken = key_at(&self.scene.camera_keys, t);
        if blend != Blend::Cut && self.key_taken(taken.map(Sel::CameraKey), t, window, cx) {
            return;
        }
        self.capture_then(false, window, cx, move |this, c, window, cx| {
            let mut k = TransformKey {
                uid: crate::model::next_uid(),
                time: t,
                position: c.position,
                rotation: c.rotation,
                blend,
                room: c.room.clone(),
                ..Default::default()
            };
            let uid = k.uid;
            this.edit(None, cx, |s| {
                if let Some(r) = c.room_ref.clone() {
                    k.room_ref = s.merge_room_ref(r);
                }
                s.camera_keys.push(k);
                true
            });
            this.select(Sel::CameraKey(uid), cx);
            let what = if blend == Blend::Cut {
                "Cut"
            } else {
                "Camera key"
            };
            let after = if taken.is_some() {
                " (after the key there)"
            } else {
                ""
            };
            this.toast(format!("{what} at {}{after}", fmt_time(t)), window, cx);
        });
    }

    /// Holds the current shot until the playhead: a key with the pose the camera has here.
    pub fn add_hold_key(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let t = self.here();
        let Some(pose) = evaluate(&self.scene.camera_keys, t) else {
            self.toast("Add a camera key first (K)", window, cx);
            return;
        };
        if self.key_taken(
            key_at(&self.scene.camera_keys, t).map(Sel::CameraKey),
            t,
            window,
            cx,
        ) {
            return;
        }
        let prev = self
            .scene
            .camera_keys
            .iter()
            .rev()
            .find(|k| k.time < t)
            .map(|k| (k.pose(), k.room.clone(), k.room_ref.clone()));
        let (pose, room, room_ref) = prev.unwrap_or((pose, String::new(), String::new()));
        let k = TransformKey {
            uid: crate::model::next_uid(),
            time: t,
            position: pose.position,
            rotation: pose.rotation,
            blend: Blend::Linear,
            room,
            room_ref,
            ..Default::default()
        };
        let uid = k.uid;
        self.edit(None, cx, |s| {
            s.camera_keys.push(k);
            true
        });
        self.select(Sel::CameraKey(uid), cx);
        self.toast(format!("Shot held until {}", fmt_time(t)), window, cx);
    }

    // ── actors ────────────────────────────────────────────────────────────────────────────

    /// The actor K / C / H / R act on, if one is armed (else they act on the camera).
    pub fn armed_actor(&self) -> Option<&Actor> {
        self.armed.as_deref().and_then(|id| self.scene.actor(id))
    }

    /// Points K / C / H back at the camera.
    pub fn arm_camera(&mut self, cx: &mut Context<Self>) {
        self.armed = None;
        if matches!(
            self.sel,
            Sel::Actor(_) | Sel::ActorKey(..) | Sel::ActorAction(..)
        ) {
            self.select(Sel::None, cx);
        }
        cx.notify();
    }

    /// K / C: a camera key from the game camera, or the armed actor's next spot.
    pub fn key_here(&mut self, blend: Blend, window: &mut Window, cx: &mut Context<Self>) {
        match self.armed_actor().map(|a| a.id.clone()) {
            Some(id) => self.add_actor_key(id, blend, window, cx),
            None => self.add_camera_key(blend, window, cx),
        }
    }

    /// H: the camera (or the armed actor) stays as it is until the playhead.
    pub fn hold_here(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        match self.armed_actor().map(|a| a.id.clone()) {
            Some(id) => self.add_actor_hold(id, window, cx),
            None => self.add_hold_key(window, cx),
        }
    }

    /// A new actor standing where the viewer aims, armed so K / C / H / R go to it.
    pub fn add_actor(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let t = self.here();
        let n = self.scene.actors.len() + 1;
        self.capture_then(true, window, cx, move |this, c, window, cx| {
            let mut actor = Actor {
                name: format!("Actor {n}"),
                face_travel: true,
                keys: vec![TransformKey {
                    uid: crate::model::next_uid(),
                    time: t,
                    position: c.position,
                    rotation: c.rotation,
                    blend: Blend::Smooth,
                    room: c.room.clone(),
                    ..Default::default()
                }],
                ..Default::default()
            };
            let (id, name) = (actor.id.clone(), actor.name.clone());
            this.edit(None, cx, |s| {
                if let Some(r) = c.room_ref.clone()
                    && let Some(k) = actor.keys.first_mut()
                {
                    k.room_ref = s.merge_room_ref(r);
                }
                s.actors.push(actor);
                true
            });
            this.select(Sel::Actor(id), cx);
            let at = if c.aimed {
                "where you aimed"
            } else {
                "at your position (nothing to stand on where you aimed)"
            };
            this.toast(
                format!("{name} placed {at} — K / C / H / R now work on it"),
                window,
                cx,
            );
        });
    }

    /// K / C for an actor: it walks (or, for a cut, jumps) to the floor the viewer aims at.
    pub fn add_actor_key(
        &mut self,
        actor_id: String,
        blend: Blend,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let t = self.here();
        let taken = self
            .scene
            .actor(&actor_id)
            .and_then(|a| key_at(&a.keys, t))
            .map(|u| Sel::ActorKey(actor_id.clone(), u));
        if blend != Blend::Cut && self.key_taken(taken.clone(), t, window, cx) {
            return;
        }
        self.capture_then(true, window, cx, move |this, c, window, cx| {
            let rotation = this.actor_facing(&actor_id, t, &c, blend);
            let mut k = TransformKey {
                uid: crate::model::next_uid(),
                time: t,
                position: c.position,
                rotation,
                blend,
                room: c.room.clone(),
                ..Default::default()
            };
            let uid = k.uid;
            if !this.edit(None, cx, |s| {
                if let Some(r) = c.room_ref.clone() {
                    k.room_ref = s.merge_room_ref(r);
                }
                s.actor_mut(&actor_id).map(|a| a.keys.push(k)).is_some()
            }) {
                return;
            }
            this.select(Sel::ActorKey(actor_id, uid), cx);
            let what = if blend == Blend::Cut {
                "Jumps"
            } else {
                "Walks"
            };
            let at = if c.aimed {
                format!("to where you aimed ({:.1} m away)", c.distance)
            } else {
                "to your position (nothing to stand on where you aimed)".into()
            };
            let after = if taken.is_some() {
                ", after the key there"
            } else {
                ""
            };
            this.toast(format!("{what} {at} at {}{after}", fmt_time(t)), window, cx);
        });
    }

    /// Which way a new actor key faces: along the walk from the previous key in the same room,
    /// else toward the viewer (the aimed capture's rotation).
    fn actor_facing(&self, actor_id: &str, t: f32, c: &Capture, blend: Blend) -> Euler {
        let prev = self
            .scene
            .actor(actor_id)
            .and_then(|a| a.keys.iter().rev().find(|k| k.time <= t + 5e-4));
        match prev {
            Some(p) if blend != Blend::Cut && self.same_captured_room(&p.room, &p.room_ref, c) => {
                yaw_toward(p.position, c.position)
                    .map(|yaw| Euler {
                        pitch: 0.,
                        yaw,
                        roll: 0.,
                    })
                    .unwrap_or(p.rotation)
            }
            _ => c.rotation,
        }
    }

    fn same_captured_room(&self, room: &str, room_ref: &str, c: &Capture) -> bool {
        match (room_ref.is_empty(), c.room_ref.as_ref()) {
            (false, Some(captured)) => self
                .scene
                .room_refs
                .iter()
                .find(|r| r.id == room_ref)
                .is_some_and(|r| {
                    r.kind == captured.kind && r.coords == captured.coords && r.yaw == captured.yaw
                }),
            (true, None) => room == c.room,
            _ => false,
        }
    }

    /// H for an actor: it stays where it is until the playhead.
    pub fn add_actor_hold(
        &mut self,
        actor_id: String,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let t = self.here();
        let Some(actor) = self.scene.actor(&actor_id) else {
            return;
        };
        let taken = key_at(&actor.keys, t).map(|u| Sel::ActorKey(actor_id.clone(), u));
        let prev = actor.keys.iter().rev().find(|k| k.time < t).cloned();
        if self.key_taken(taken, t, window, cx) {
            return;
        }
        let Some(prev) = prev else {
            self.toast("Place the actor first (K)", window, cx);
            return;
        };
        let k = TransformKey {
            uid: crate::model::next_uid(),
            time: t,
            blend: Blend::Linear,
            ..prev
        };
        let uid = k.uid;
        self.edit(None, cx, |s| {
            s.actor_mut(&actor_id).map(|a| a.keys.push(k)).is_some()
        });
        self.select(Sel::ActorKey(actor_id, uid), cx);
        self.toast(format!("Stands still until {}", fmt_time(t)), window, cx);
    }

    /// P: moves the selected key to the game — a camera key to the viewer's camera, an actor key
    /// to the floor the viewer aims at, anything else with a position to the viewer.
    pub fn place_selected(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let sel = self.sel.clone();
        let actor_key = matches!(sel, Sel::ActorKey(..));
        let has_pose = match &sel {
            Sel::CameraKey(_) | Sel::ActorKey(..) | Sel::LightKey(..) => true,
            Sel::Event(u) => self
                .scene
                .events
                .iter()
                .any(|e| e.uid == *u && matches!(e.kind.as_str(), "Explosion" | "Schematic")),
            Sel::Audio(u) => self.scene.audio.iter().any(|a| a.uid == *u && a.is_spatial),
            _ => false,
        };
        if !has_pose {
            self.toast(
                "Select a key (or a positioned event) to place it",
                window,
                cx,
            );
            return;
        }
        self.capture_then(actor_key, window, cx, move |this, c, window, cx| {
            this.edit(None, cx, |s| set_pose(s, &sel, &c, actor_key));
            let at = if !actor_key {
                "where you are"
            } else if c.aimed {
                "where you aimed"
            } else {
                "at your position"
            };
            this.toast(format!("Moved {at}"), window, cx);
        });
    }

    /// Turns the selected actor key toward the viewer.
    pub fn face_viewer(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let Sel::ActorKey(a, u) = self.sel.clone() else {
            return;
        };
        self.capture_then(false, window, cx, move |this, c, window, cx| {
            let mut other_room = false;
            this.edit(None, cx, |s| {
                let captured = c.room_ref.clone().map(|r| s.merge_room_ref(r));
                let Some(k) = s
                    .actor_mut(&a)
                    .and_then(|a| a.keys.iter_mut().find(|k| k.uid == u))
                else {
                    return false;
                };
                if if !k.room_ref.is_empty() && captured.is_some() {
                    Some(k.room_ref.as_str()) != captured.as_deref()
                } else {
                    k.room != c.room
                } {
                    other_room = true;
                    return false;
                }
                let Some(yaw) = yaw_toward(k.position, c.position) else {
                    return false;
                };
                if k.room_ref.is_empty() {
                    k.room_ref = captured.unwrap_or_default();
                }
                k.rotation = Euler {
                    pitch: 0.,
                    yaw,
                    roll: 0.,
                };
                true
            });
            if other_room {
                this.toast("You are in another room than this key", window, cx);
            }
        });
    }

    // ── path recording ────────────────────────────────────────────────────────────────────

    /// R: records the armed actor's path from the playhead by moving in game. The scene starts
    /// once the viewer moves; R, Space or Esc stops and turns the walk into keys.
    pub fn toggle_record(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if self.rec.is_some() {
            self.stop_record(window, cx);
            return;
        }
        let Some(actor) = self.armed_actor().map(|a| a.id.clone()) else {
            self.toast(
                "Select an actor first — R records its path while you move in game",
                window,
                cx,
            );
            return;
        };
        if !self.online {
            self.toast("Connect to the game to record", window, cx);
            return;
        }
        if self.playing {
            self.time = self.clock_time();
            self.stop_local();
        }
        let (scene, from) = (self.scene.clone(), self.here());
        self.rec = Some(Rec {
            actor: actor.clone(),
            rolling: false,
        });
        self.run(
            window,
            cx,
            move |api| api.record_start(&scene, &actor, from),
            |this, r, window, cx| match r {
                Ok(()) => {
                    this.toast("Recording — start moving in game; R stops", window, cx);
                    if this.viewport.health().window.is_some() {
                        this.focus_game(window, cx);
                    }
                }
                Err(e) => {
                    this.rec = None;
                    this.toast(e, window, cx);
                }
            },
        );
        cx.notify();
    }

    pub fn stop_record(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let Some(rec) = self.rec.take() else { return };
        if self.playing {
            self.time = self.clock_time();
            self.stop_local();
        }
        self.run(
            window,
            cx,
            |api| api.record_stop(),
            move |this, r, window, cx| match r {
                Ok(r) if r.started && !r.samples.is_empty() => {
                    this.apply_recording(&rec.actor, &r.samples, &r.rooms, window, cx)
                }
                Ok(_) => this.toast("Recording cancelled — you did not move", window, cx),
                Err(e) => this.toast(e, window, cx),
            },
        );
        cx.notify();
    }

    /// Replaces the actor's keys over the recorded span with the simplified walk.
    fn apply_recording(
        &mut self,
        actor: &str,
        samples: &[PathSample],
        recording_rooms: &std::collections::HashMap<String, RoomRef>,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let mut keys = simplify_path(samples, 0.05, 4.);
        let (Some(first), Some(last)) = (keys.first(), keys.last()) else {
            return;
        };
        let (t0, t1, n) = (first.time, last.time, keys.len());
        let mut replaced = 0;
        let edited = self.edit(None, cx, |s| {
            let mut ids = std::collections::HashMap::new();
            // Each recording room key represents an instance; preserve it even when its RoomType repeats.
            for sample in samples {
                if !sample.room_key.is_empty()
                    && !ids.contains_key(&sample.room_key)
                    && let Some(r) = recording_rooms.get(&sample.room_key)
                {
                    ids.insert(sample.room_key.clone(), s.merge_room_ref(r.clone()));
                }
            }
            for key in &mut keys {
                if let Some(id) = ids.get(&key.room_ref) {
                    key.room_ref = id.clone();
                } else {
                    key.room_ref.clear();
                }
            }
            let Some(a) = s.actor_mut(actor) else {
                return false;
            };
            let before = a.keys.len();
            a.keys.retain(|k| k.time < t0 - 5e-4 || k.time > t1 + 5e-4);
            replaced = before - a.keys.len();
            a.keys.extend(keys);
            true
        });
        if !edited {
            self.toast("The actor is gone — recording dropped", window, cx);
            return;
        }
        self.select(Sel::Actor(actor.to_string()), cx);
        self.seek(t1, cx);
        let note = if replaced > 0 {
            format!(", replacing {replaced} keys there")
        } else {
            String::new()
        };
        self.toast(
            format!(
                "Recorded {} → {} ({n} keys{note})",
                fmt_time(t0),
                fmt_time(t1)
            ),
            window,
            cx,
        );
    }

    pub fn add_light(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let t = self.here();
        let n = self.scene.lights.len() + 1;
        self.capture_then(false, window, cx, move |this, c, _, cx| {
            let key = LightKey {
                uid: crate::model::next_uid(),
                time: t,
                position: c.position,
                intensity: 400.,
                range: 14.,
                room: c.room.clone(),
                ..Default::default()
            };
            let uid = key.uid;
            let mut light = LightTrack {
                name: format!("Light {n}"),
                keys: vec![key],
                ..Default::default()
            };
            let id = light.id.clone();
            this.edit(None, cx, |s| {
                if let Some(r) = c.room_ref.clone() {
                    light.keys[0].room_ref = s.merge_room_ref(r);
                }
                s.lights.push(light);
                true
            });
            this.select(Sel::LightKey(id, uid), cx);
        });
    }

    pub fn add_light_key(&mut self, light_id: String, window: &mut Window, cx: &mut Context<Self>) {
        let t = self.here();
        self.capture_then(false, window, cx, move |this, c, _, cx| {
            let mut uid = 0;
            this.edit(None, cx, |s| {
                let room_id = c
                    .room_ref
                    .clone()
                    .map(|r| s.merge_room_ref(r))
                    .unwrap_or_default();
                let Some(l) = s.light_mut(&light_id) else {
                    return false;
                };
                let last = l.keys.last().cloned().unwrap_or_default();
                let mut k = LightKey {
                    uid: crate::model::next_uid(),
                    time: t,
                    position: c.position,
                    room: c.room.clone(),
                    ..last
                };
                k.room_ref = room_id;
                uid = k.uid;
                l.keys.push(k);
                true
            });
            this.select(Sel::LightKey(light_id, uid), cx);
        });
    }

    pub fn add_event(&mut self, cx: &mut Context<Self>) {
        let t = self.here();
        let mut ev = GameEvent {
            uid: crate::model::next_uid(),
            time: t,
            text: "<size=28>Text</size>".into(),
            ..Default::default()
        };
        ev.apply_kind_defaults("Hint");
        let uid = ev.uid;
        self.edit(None, cx, |s| {
            s.events.push(ev);
            true
        });
        self.select(Sel::Event(uid), cx);
    }

    pub fn add_audio(&mut self, cx: &mut Context<Self>) {
        let t = self.here();
        let clip = self
            .catalog
            .audio_files
            .first()
            .cloned()
            .unwrap_or_default();
        let a = AudioCue {
            uid: crate::model::next_uid(),
            time: t,
            clip_path: clip,
            ..Default::default()
        };
        let uid = a.uid;
        self.edit(None, cx, |s| {
            s.audio.push(a);
            true
        });
        self.select(Sel::Audio(uid), cx);
    }

    pub fn add_room_light(&mut self, cx: &mut Context<Self>) {
        let t = self.here();
        let room = self
            .status
            .as_ref()
            .and_then(|s| s.target.as_ref())
            .map(|t| t.room.clone())
            .filter(|r| r != "Unknown")
            .or_else(|| self.catalog.rooms.first().cloned())
            .unwrap_or_else(|| "Surface".into());
        let r = RoomLight {
            uid: crate::model::next_uid(),
            time: t,
            room,
            lights_on: false,
            ..Default::default()
        };
        let uid = r.uid;
        self.edit(None, cx, |s| {
            s.room_lights.push(r);
            true
        });
        self.select(Sel::RoomLight(uid), cx);
    }

    pub fn pin_action(
        &mut self,
        actor_id: String,
        path: String,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let t = self.here();
        let pin = ActionPin {
            uid: crate::model::next_uid(),
            time: t,
            path,
        };
        let uid = pin.uid;
        self.edit(None, cx, |s| {
            let Some(a) = s.actor_mut(&actor_id) else {
                return false;
            };
            a.actions.push(pin);
            true
        });
        self.select(Sel::ActorAction(actor_id, uid), cx);
        self.toast(
            format!("Action pinned at {}", crate::model::fmt_time(t)),
            window,
            cx,
        );
    }

    pub fn fetch_actions(&mut self, actor_id: String, window: &mut Window, cx: &mut Context<Self>) {
        self.fetching_actions = Some(actor_id.clone());
        let (scene, t) = (self.scene.clone(), self.time);
        let cam = self.prefs.cam_preview && !scene.camera_keys.is_empty();
        let id = actor_id.clone();
        self.run(
            window,
            cx,
            move |api| {
                // The dummy exists only inside a live preview: spawn it, give it a moment.
                api.scrub(&scene, t, cam)?;
                let mut last = Err(String::new());
                for wait in [400u64, 900, 1500] {
                    std::thread::sleep(Duration::from_millis(wait));
                    last = api.actor_actions(&id);
                    if last.is_ok() {
                        break;
                    }
                }
                last
            },
            move |this, r, window, cx| {
                this.fetching_actions = None;
                match r {
                    Ok(list) => {
                        this.toast(format!("{} actions", list.len()), window, cx);
                        this.actions_cache.insert(actor_id, list);
                    }
                    Err(e) => this.toast(e, window, cx),
                }
            },
        );
    }

    pub fn fire_action(
        &mut self,
        actor_id: String,
        path: String,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        self.run(
            window,
            cx,
            move |api| api.fire_action(&actor_id, &path),
            |this, r, window, cx| match r {
                Ok(_) => this.toast("Action fired", window, cx),
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn test_event(&mut self, uid: u64, window: &mut Window, cx: &mut Context<Self>) {
        let Some(ev) = self.scene.events.iter().find(|e| e.uid == uid).cloned() else {
            return;
        };
        let scene = self.scene.clone();
        self.run(
            window,
            cx,
            move |api| api.test_event(&scene, &ev),
            |this, r, window, cx| match r {
                Ok(m) => this.toast(
                    if m.is_empty() {
                        "Event fired".to_string()
                    } else {
                        m
                    },
                    window,
                    cx,
                ),
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn teleport_to(&mut self, sel: Sel, window: &mut Window, cx: &mut Context<Self>) {
        let pose = match &sel {
            Sel::CameraKey(u) => self
                .scene
                .camera_keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.position, k.rotation, k.room.clone(), k.room_ref.clone())),
            Sel::ActorKey(a, u) => self
                .scene
                .actor(a)
                .and_then(|a| a.keys.iter().find(|k| k.uid == *u))
                .map(|k| (k.position, k.rotation, k.room.clone(), k.room_ref.clone())),
            Sel::Actor(a) => self.scene.actor(a).and_then(|a| {
                evaluate(&a.keys, self.time).and_then(|p| {
                    a.keys
                        .iter()
                        .rev()
                        .find(|k| k.time <= self.time)
                        .map(|k| (p.position, p.rotation, k.room.clone(), k.room_ref.clone()))
                })
            }),
            Sel::LightKey(l, u) => self
                .scene
                .light(l)
                .and_then(|l| l.keys.iter().find(|k| k.uid == *u))
                .map(|k| {
                    (
                        k.position,
                        Default::default(),
                        k.room.clone(),
                        k.room_ref.clone(),
                    )
                }),
            Sel::Event(u) => self
                .scene
                .events
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| (k.position, k.rotation, k.room.clone(), k.room_ref.clone())),
            Sel::Audio(u) => self.scene.audio.iter().find(|k| k.uid == *u).map(|k| {
                (
                    k.position,
                    Default::default(),
                    k.room.clone(),
                    k.room_ref.clone(),
                )
            }),
            _ => None,
        };
        let Some((pos, rot, room, room_ref)) = pose else {
            return;
        };
        let anchor = self.scene.anchor_room.clone();
        let room_ref = self
            .scene
            .room_refs
            .iter()
            .find(|r| r.id == room_ref)
            .cloned();
        self.run(
            window,
            cx,
            move |api| api.teleport(&anchor, &room, room_ref.as_ref(), pos, rot),
            |this, r, window, cx| match r {
                Ok(()) => this.toast("Moved the viewer there", window, cx),
                Err(e) => this.toast(e, window, cx),
            },
        );
    }

    pub fn set_target(&mut self, id: i32, window: &mut Window, cx: &mut Context<Self>) {
        self.run(
            window,
            cx,
            move |api| api.set_target(id),
            |this, r, window, cx| {
                if let Err(e) = r {
                    this.toast(e, window, cx);
                }
            },
        );
    }

    // ── transport ──────────────────────────────────────────────────────────────────────────

    fn clock_time(&self) -> f32 {
        match self.play_clock {
            Some((at, from)) => {
                let t = from + at.elapsed().as_secs_f32();
                let d = self.scene.duration.max(0.01);
                if self.scene.looping { t % d } else { t.min(d) }
            }
            None => self.time,
        }
    }

    fn stop_local(&mut self) {
        self.playing = false;
        self.play_clock = None;
    }

    pub fn toggle_play(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if self.rec.is_some() {
            self.stop_record(window, cx);
            return;
        }
        if self.playing {
            self.time = self.clock_time();
            self.stop_local();
            self.run(window, cx, |api| api.pause(), |_, _, _, _| {});
            cx.notify();
            return;
        }
        if self.time >= self.scene.duration - 0.01 {
            self.time = 0.;
        }
        let (scene, from) = (self.scene.clone(), self.time);
        let cam = self.prefs.cam_preview && !scene.camera_keys.is_empty();
        self.playing = true;
        self.play_clock = Some((Instant::now(), from));
        self.run(
            window,
            cx,
            move |api| api.play(&scene, from, cam),
            move |this, r, window, cx| match r {
                // The game starts when the request lands; count from here, not from the click.
                Ok(()) if this.playing => {
                    this.play_clock = Some((Instant::now(), from));
                    this.synced_rev = Some(this.live_rev);
                }
                Ok(()) => {}
                Err(e) => {
                    this.stop_local();
                    this.toast(e, window, cx);
                }
            },
        );
        cx.notify();
    }

    pub fn stop(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.stop_local();
        self.synced_rev = None;
        self.time = 0.;
        self.scroll_x = 0.;
        self.run(
            window,
            cx,
            |api| api.stop(),
            |this, r, window, cx| match r {
                Ok(()) => this.toast("Preview stopped — dummies removed", window, cx),
                Err(e) => this.toast(e, window, cx),
            },
        );
        cx.notify();
    }

    /// Moves the playhead (pausing playback) and mirrors it in the game.
    pub fn seek(&mut self, t: f32, cx: &mut Context<Self>) {
        let t = t.clamp(0., self.scene.duration);
        if self.playing {
            self.stop_local();
            // The game keeps playing unless told; a live scrub pauses it too, but Live may be off.
            let api = self.api.clone();
            cx.background_executor()
                .spawn(async move { api.pause() })
                .detach();
        }
        if (t - self.time).abs() > f32::EPSILON {
            self.time = t;
            self.push_live(cx);
        }
        if self.drag.is_none() {
            self.ensure_visible(t);
        }
        cx.notify();
    }

    /// Sends the scene and playhead to the game. One request in flight; the newest state wins.
    pub fn push_live(&mut self, cx: &mut Context<Self>) {
        if !self.prefs.live || !self.online || self.playing || self.rec.is_some() {
            return;
        }
        if self.scrub_busy {
            self.scrub_again = true;
            return;
        }
        self.scrub_busy = true;
        let (api, t, rev) = (self.api.clone(), self.time, self.live_rev);
        let cam = self.prefs.cam_preview && !self.scene.camera_keys.is_empty();
        // Only the playhead moved since the last sync: send the time, not the whole scene. A bridge
        // without a preview (or an older plugin without /seek) gets the full scrub instead.
        let only_time = self.synced_rev == Some(rev);
        let scene = self.scene.clone();
        let task = cx.background_executor().spawn(async move {
            if only_time && matches!(api.seek(t, cam), Ok(true)) {
                return Ok(());
            }
            api.scrub(&scene, t, cam)
        });
        cx.spawn(async move |this, cx| {
            let r = task.await;
            let _ = this.update(cx, |this, cx| {
                this.scrub_busy = false;
                this.synced_rev = r.is_ok().then_some(rev);
                this.live_error = r.err();
                if std::mem::take(&mut this.scrub_again) {
                    this.push_live(cx);
                }
                cx.notify();
            });
        })
        .detach();
    }

    // ── window ─────────────────────────────────────────────────────────────────────────────

    pub fn toggle_pin(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.prefs.pinned = !self.prefs.pinned;
        self.save_prefs();
        self.apply_pin(window, cx);
        cx.notify();
    }

    fn apply_pin(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let surface = keep_above::surface_of(window);
        let on = self.prefs.pinned;
        let task = cx
            .background_executor()
            .spawn(async move { keep_above::set(surface, on) });
        cx.spawn_in(window, async move |this, cx| {
            let r = task.await;
            let _ = this.update_in(cx, |this, window, cx| match r {
                Ok(_) => this.toast(
                    if on {
                        "Kept on top"
                    } else {
                        "No longer kept on top"
                    },
                    window,
                    cx,
                ),
                Err(e) => {
                    this.prefs.pinned = false;
                    this.save_prefs();
                    this.toast(e.to_string(), window, cx);
                    cx.notify();
                }
            });
        })
        .detach();
    }

    // ── keyboard & pointer ─────────────────────────────────────────────────────────────────

    fn on_key(&mut self, ev: &KeyDownEvent, window: &mut Window, cx: &mut Context<Self>) {
        let ks = &ev.keystroke;
        let m = ks.modifiers;
        let key = ks.key.as_str();
        if m.control && key == "s" {
            self.save(false, window, cx);
            cx.stop_propagation();
            return;
        }
        if key == "escape" && self.rec.is_some() {
            self.stop_record(window, cx);
            cx.stop_propagation();
            return;
        }
        if key == "escape" {
            if !self.focus.is_focused(window) {
                self.focus_root(window, cx);
            } else {
                self.confirm = None;
                if self.extras.is_empty() {
                    self.select(Sel::None, cx);
                } else {
                    self.extras.clear();
                    cx.notify();
                }
            }
            cx.stop_propagation();
            return;
        }
        // Typing in a field: leave every other key to it.
        if !self.focus.is_focused(window) {
            return;
        }
        let step = if m.shift {
            1.0
        } else if m.control {
            0.01
        } else {
            0.1
        };
        let nudge = if m.control {
            0.01
        } else if m.shift {
            1.0
        } else {
            self.snap_step()
        };
        let handled = match (key, m.control, m.alt) {
            ("space", false, _) => {
                self.toggle_play(window, cx);
                true
            }
            ("k", false, false) => {
                self.key_here(Blend::Smooth, window, cx);
                true
            }
            ("c", false, false) => {
                self.key_here(Blend::Cut, window, cx);
                true
            }
            ("p", false, false) => {
                self.place_selected(window, cx);
                true
            }
            ("r", false, false) => {
                self.toggle_record(window, cx);
                true
            }
            ("h", false, false) => {
                self.hold_here(window, cx);
                true
            }
            ("left", _, true) => {
                self.nudge_selected(-nudge, cx);
                true
            }
            ("right", _, true) => {
                self.nudge_selected(nudge, cx);
                true
            }
            ("left", _, false) => {
                self.seek(((self.time - step).max(0.) * 1000.).round() / 1000., cx);
                true
            }
            ("right", _, false) => {
                self.seek(((self.time + step) * 1000.).round() / 1000., cx);
                true
            }
            ("[", false, false) => {
                self.jump(-1, cx);
                true
            }
            ("]", false, false) => {
                self.jump(1, cx);
                true
            }
            ("m", false, false) if m.shift => {
                let uid = crate::model::next_uid();
                let t = self.time;
                let label = format!("Marker {}", self.scene.markers.len() + 1);
                self.edit(None, cx, |s| {
                    s.markers.push(crate::model::Marker {
                        uid,
                        time: t,
                        label,
                    });
                    true
                });
                self.select(Sel::Marker(uid), cx);
                true
            }
            ("m", false, false) => {
                self.move_selected_to_playhead(cx);
                true
            }
            ("t", false, false) => {
                self.start_time_edit(window, cx);
                true
            }
            ("home", ..) => {
                self.seek(0., cx);
                self.scroll_x = 0.;
                true
            }
            ("end", ..) => {
                self.seek(self.scene.duration, cx);
                true
            }
            ("delete" | "backspace", false, false) => {
                self.delete_selected(true, window, cx);
                true
            }
            ("z", true, _) if m.shift => {
                self.redo(window, cx);
                true
            }
            ("z", true, _) => {
                self.undo(window, cx);
                true
            }
            ("y", true, _) => {
                self.redo(window, cx);
                true
            }
            ("a", true, _) => {
                self.set_group(crate::selection::timeline_items(&self.scene), cx);
                true
            }
            ("c", true, _) => {
                self.clipboard =
                    crate::selection::Clipboard::copy(&self.scene, &self.selected_items());
                true
            }
            ("v", true, _) => {
                if let Some(clip) = self.clipboard.clone() {
                    let mut copies = Vec::new();
                    let mut skipped = 0;
                    let t = self.here();
                    if self.edit(None, cx, |s| {
                        (copies, skipped) = clip.paste(s, t);
                        !copies.is_empty()
                    }) {
                        self.set_group(copies, cx);
                    }
                    if skipped > 0 {
                        self.toast(
                            format!("{skipped} items skipped: track missing"),
                            window,
                            cx,
                        );
                    }
                }
                true
            }
            ("d", true, _) => {
                self.duplicate_selected(cx);
                true
            }
            ("b", true, _) => {
                self.prefs.sidebar = !self.prefs.sidebar;
                self.save_prefs();
                cx.notify();
                true
            }
            ("=" | "+", false, _) => {
                self.zoom_by(1.25, None, cx);
                true
            }
            ("-", false, _) => {
                self.zoom_by(0.8, None, cx);
                true
            }
            ("f", false, false) => {
                self.fit(cx);
                true
            }
            _ => false,
        };
        if handled {
            cx.stop_propagation();
        }
    }

    fn on_drag_move(&mut self, ev: &MouseMoveEvent, window: &mut Window, cx: &mut Context<Self>) {
        let Some(drag) = self.drag.clone() else {
            return;
        };
        if ev.pressed_button != Some(MouseButton::Left) {
            self.end_drag(cx);
            return;
        }
        let x = ev.position.x.as_f32();
        if matches!(drag, Drag::Seek | Drag::Item { moved: true, .. }) {
            self.edge_scroll(x);
        }
        match drag {
            Drag::Seek => {
                let t = self.drop_time(self.x_to_time(x), None, false, ev.modifiers.alt);
                self.seek(t, cx);
            }
            Drag::Box { x0, y0, .. } => {
                self.drag = Some(Drag::Box {
                    x0,
                    y0,
                    x,
                    y: ev.position.y.as_f32(),
                });
                cx.notify();
            }
            Drag::Item {
                sel,
                start_x,
                start_t,
                start_scroll,
                moved,
                originals,
            } => {
                if !moved && (x - start_x).abs() < 3. {
                    return;
                }
                if !moved {
                    self.history.record(&self.scene, None);
                    self.drag = Some(Drag::Item {
                        sel: sel.clone(),
                        start_x,
                        start_t,
                        start_scroll,
                        moved: true,
                        originals: originals.clone(),
                    });
                }
                let raw = start_t + (x - start_x + self.scroll_x - start_scroll) / self.prefs.zoom;
                let t = self.drop_time(raw, Some(&sel), true, ev.modifiers.alt);
                let earliest = originals
                    .iter()
                    .map(|(_, t)| *t)
                    .fold(f32::INFINITY, f32::min);
                let delta = (t - start_t).max(-earliest);
                let mut changed = false;
                for (item, original) in &originals {
                    changed |= item.set_time(&mut self.scene, original + delta);
                }
                if changed {
                    self.scene.normalize();
                    self.insp.mark_stale();
                    self.bump();
                    self.time = (start_t + delta).min(self.scene.duration);
                    self.push_live(cx);
                }
                cx.notify();
            }
            Drag::Split { start_y, start_h } => {
                let h = (start_h - (ev.position.y.as_f32() - start_y)).clamp(
                    150.,
                    (window.viewport_size().height.as_f32() - 220.).max(150.),
                );
                self.prefs.timeline_h = h;
                cx.notify();
            }
        }
    }

    fn on_drag_end(&mut self, _: &MouseUpEvent, _: &mut Window, cx: &mut Context<Self>) {
        self.end_drag(cx);
    }

    fn end_drag(&mut self, cx: &mut Context<Self>) {
        if let Some(Drag::Box { x0, y0, x, y }) = self.drag.clone() {
            let (a, b) = (
                self.x_to_time(x0).min(self.x_to_time(x)),
                self.x_to_time(x0).max(self.x_to_time(x)),
            );
            let mut selected = Vec::new();
            for (top, bottom, items) in self.box_rows.borrow().values() {
                if *bottom >= y0.min(y) && *top <= y0.max(y) {
                    selected.extend(
                        items
                            .iter()
                            .filter(|i| i.time(&self.scene).is_some_and(|t| t >= a && t <= b))
                            .cloned(),
                    );
                }
            }
            self.set_group(selected, cx);
        }
        if let Some(Drag::Split { .. }) = self.drag {
            self.save_prefs();
        }
        if self.drag.take().is_some() {
            cx.notify();
        }
    }

    // ── render ─────────────────────────────────────────────────────────────────────────────

    fn render_titlebar(&self, p: &Palette, cx: &mut Context<Self>) -> impl IntoElement + use<> {
        let (toggle, next) = theme_toggle(self.prefs.theme);
        let (pill_color, pill_text) = match (&self.status, self.online) {
            (_, false)
                if self
                    .bridge_error
                    .as_deref()
                    .is_some_and(|e| e.starts_with("Auth failed")) =>
            {
                (p.red, "Auth failed · check token file".to_string())
            }
            (_, false) => (p.red, "Offline".to_string()),
            (Some(st), true) if st.protocol < 3 => (
                p.amber,
                "Plugin is older than this Studio — update the plugin".to_string(),
            ),
            (Some(st), true) if st.protocol > 3 => (p.amber, "Update Studio".to_string()),
            (Some(st), true) => (
                p.green,
                match st.round_state.as_str() {
                    "Lobby" => "Connected · Lobby".to_string(),
                    "InProgress" => "Connected · Round".to_string(),
                    other => format!("Connected · {other}"),
                },
            ),
            (None, true) => (p.amber, "Connecting…".to_string()),
        };
        let pinned = self.prefs.pinned;
        title_bar(
            p,
            Lucide::Clapperboard,
            "Filmmaker Studio",
            build_info!().label(),
            h_flex()
                .gap_1()
                .items_center()
                .child(pill(p, pill_text, pill_color).mr_2())
                .child(
                    button("tb-sidebar")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::PanelLeft)
                        .tooltip(if self.prefs.sidebar {
                            "Hide scenes (Ctrl+B)"
                        } else {
                            "Show scenes (Ctrl+B)"
                        })
                        .on_click(cx.listener(|this, _, _, cx| {
                            this.prefs.sidebar = !this.prefs.sidebar;
                            this.save_prefs();
                            cx.notify();
                        })),
                )
                .child(
                    button("tb-pin")
                        .ghost()
                        .xsmall()
                        .icon(if pinned { Lucide::PinOff } else { Lucide::Pin })
                        .when(pinned, |b| b.selected(true))
                        .tooltip(if pinned {
                            "Stop keeping on top"
                        } else {
                            "Keep on top of other windows"
                        })
                        .on_click(cx.listener(|this, _, window, cx| this.toggle_pin(window, cx))),
                )
                .child(toggle.on_click(cx.listener(move |this, _, window, cx| {
                    this.prefs.theme = next;
                    this.save_prefs();
                    theme::apply(next, Some(window), cx);
                    cx.notify();
                }))),
        )
    }

    fn render_sidebar(&self, p: &Palette, cx: &mut Context<Self>) -> impl IntoElement + use<> {
        let dirty = self.dirty();
        let current = self.scene.name.clone();
        let mut list = v_flex()
            .id("scene-list")
            .flex_1()
            .min_h_0()
            .overflow_y_scroll()
            .gap_0p5();

        // The open scene first when it has never been saved.
        if self.saved.is_none() {
            list = list.child(list_row(
                p,
                "scene-unsaved",
                true,
                Some(p.amber),
                current.clone(),
                "Not saved yet",
            ));
        }
        if self.scenes.is_empty() && self.saved.is_some() {
            list = list.child(
                div()
                    .px_3()
                    .py_2()
                    .text_size(px(12.))
                    .text_color(p.muted)
                    .child("No saved scenes"),
            );
        }
        for (i, name) in self.scenes.iter().enumerate() {
            let active = *name == current && self.saved.is_some();
            let lobby = self.lobby.as_deref() == Some(name.as_str());
            let sub = match (active && dirty, lobby) {
                (true, true) => "Lobby · unsaved changes",
                (true, false) => "Unsaved changes",
                (false, true) => "Lobby animation",
                (false, false) => "Scene",
            };
            let dotc = if active && dirty {
                Some(p.amber)
            } else if lobby {
                Some(p.green)
            } else {
                Some(p.faint)
            };
            let n = name.clone();
            list = list.child(
                list_row(p, ("scene", i), active, dotc, name.clone(), sub).on_click(
                    cx.listener(move |this, _, window, cx| {
                        this.request_open(n.clone(), window, cx)
                    }),
                ),
            );
        }

        let discard = match &self.confirm {
            Some(Confirm::Discard(name)) => Some(name.clone()),
            _ => None,
        };
        let save_conflict = matches!(self.confirm, Some(Confirm::SaveConflict(_)));

        let st = self.status.clone();
        let target = st.as_ref().and_then(|s| s.target.clone());
        let players = st.map(|s| s.players).unwrap_or_default();
        let pose_text = target
            .as_ref()
            .map(|t| {
                format!(
                    "{:.2}, {:.2}, {:.2}\n{:.1}°, {:.1}°",
                    t.position.x, t.position.y, t.position.z, t.rotation.pitch, t.rotation.yaw
                )
            })
            .unwrap_or_default();

        sidebar(p)
            .child(
                h_flex()
                    .items_center()
                    .justify_between()
                    .pb_1()
                    .child(nav_label(p, "Scenes").pt_0().pb_0())
                    .child(
                        button("new-scene")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::Plus)
                            .tooltip("New scene")
                            .on_click(
                                cx.listener(|this, _, window, cx| this.new_scene(window, cx)),
                            ),
                    ),
            )
            .child(
                h_flex()
                    .gap_1()
                    .child(
                        button("new-template")
                            .outline()
                            .xsmall()
                            .label("New from template…")
                            .on_click(
                                cx.listener(|this, _, window, cx| this.show_templates(window, cx)),
                            ),
                    )
                    .child(
                        button("import-scene")
                            .outline()
                            .xsmall()
                            .label("Import…")
                            .on_click(
                                cx.listener(|this, _, window, cx| this.import_scene(window, cx)),
                            ),
                    ),
            )
            .when_some(self.template_picker.clone(), |d, names| {
                d.child(v_flex().gap_0p5().children(names.into_iter().map(|name| {
                    let label = name.clone();
                    button(format!("template-{name}"))
                        .ghost()
                        .xsmall()
                        .label(label)
                        .on_click(cx.listener(move |this, _, window, cx| {
                            this.open_template(name.clone(), window, cx)
                        }))
                })))
            })
            .child(list)
            .when_some(discard, |d, name| {
                d.child(
                    v_flex()
                        .mt_2()
                        .p_3()
                        .gap_2()
                        .rounded(px(10.))
                        .border_1()
                        .border_color(p.amber.opacity(0.5))
                        .bg(p.amber.opacity(0.06))
                        .child(
                            div()
                                .text_size(px(12.))
                                .text_color(p.fg_2)
                                .child(format!("Unsaved changes in {current}.")),
                        )
                        .child(
                            h_flex()
                                .gap_2()
                                .child(
                                    button("discard-open")
                                        .danger()
                                        .xsmall()
                                        .label(format!("Discard, open {name}"))
                                        .on_click(cx.listener(move |this, _, window, cx| {
                                            this.confirm = None;
                                            this.open_scene(name.clone(), window, cx)
                                        })),
                                )
                                .child(
                                    button("discard-cancel")
                                        .ghost()
                                        .xsmall()
                                        .label("Cancel")
                                        .on_click(cx.listener(|this, _, _, cx| {
                                            this.confirm = None;
                                            cx.notify();
                                        })),
                                ),
                        ),
                )
            })
            .when(save_conflict, |d| {
                d.child(
                    v_flex()
                        .mt_2()
                        .p_3()
                        .gap_2()
                        .rounded(px(10.))
                        .border_1()
                        .border_color(p.amber.opacity(0.5))
                        .bg(p.amber.opacity(0.06))
                        .child(
                            div()
                                .text_size(px(12.))
                                .text_color(p.fg_2)
                                .child("This scene changed on disk."),
                        )
                        .child(
                            h_flex()
                                .gap_1()
                                .child(
                                    button("conflict-overwrite")
                                        .danger()
                                        .xsmall()
                                        .label("Overwrite")
                                        .on_click(cx.listener(|this, _, window, cx| {
                                            this.resolve_save_conflict("overwrite", window, cx)
                                        })),
                                )
                                .child(
                                    button("conflict-copy")
                                        .outline()
                                        .xsmall()
                                        .label("Save as a copy")
                                        .on_click(cx.listener(|this, _, window, cx| {
                                            this.resolve_save_conflict("copy", window, cx)
                                        })),
                                )
                                .child(
                                    button("conflict-reload")
                                        .ghost()
                                        .xsmall()
                                        .label("Reload")
                                        .on_click(cx.listener(|this, _, window, cx| {
                                            this.resolve_save_conflict("reload", window, cx)
                                        })),
                                ),
                        ),
                )
            })
            .child(
                status_card(p, "viewer-card")
                    .mt_2()
                    .child(
                        h_flex()
                            .justify_between()
                            .items_center()
                            .child(
                                div()
                                    .text_size(px(12.))
                                    .font_weight(FontWeight::MEDIUM)
                                    .child("Viewer"),
                            )
                            .child(
                                h_flex()
                                    .gap_1p5()
                                    .items_center()
                                    .child(dot(if target.is_some() { p.green } else { p.faint }))
                                    .child(
                                        div().text_size(px(11.5)).text_color(p.muted).child(
                                            target
                                                .as_ref()
                                                .map(|t| t.room.clone())
                                                .unwrap_or_else(|| "No player".into()),
                                        ),
                                    ),
                            ),
                    )
                    .child(
                        div().text_size(px(12.5)).text_color(p.fg).truncate().child(
                            target
                                .as_ref()
                                .map(|t| t.nickname.clone())
                                .unwrap_or_else(|| "Join the server to capture poses".into()),
                        ),
                    )
                    .when(!pose_text.is_empty(), |d| {
                        d.child(
                            div()
                                .font_family(FONT_MONO)
                                .text_size(px(11.))
                                .text_color(p.muted)
                                .child(sel("viewer-pose", pose_text.clone())),
                        )
                    })
                    .when(players.len() > 1, |d| {
                        let current = target.as_ref().map(|t| t.id);
                        d.child(
                            h_flex()
                                .flex_wrap()
                                .gap_1()
                                .children(players.iter().map(|pl| {
                                    let id = pl.id;
                                    choice(
                                        p,
                                        ("viewer", id as u64),
                                        pl.nickname.clone(),
                                        current == Some(id),
                                    )
                                    .on_click(cx.listener(
                                        move |this, _, window, cx| this.set_target(id, window, cx),
                                    ))
                                })),
                        )
                    })
                    .on_click(cx.listener(move |this, _, window, cx| {
                        if !pose_text.is_empty() {
                            this.copy(pose_text.clone(), "Pose", window, cx);
                        }
                    })),
            )
    }

    fn render_offline(&self, p: &Palette, cx: &mut Context<Self>) -> Option<AnyElement> {
        if self.online {
            return None;
        }
        let cmd = "slc cs studio start";
        Some(
            h_flex()
                .id("offline-banner")
                .px_4()
                .py_2()
                .gap_3()
                .items_center()
                .border_b_1()
                .border_color(p.border)
                .bg(p.surface)
                .child(dot(p.red))
                .child(
                    v_flex()
                        .flex_1()
                        .min_w_0()
                        .child(div().text_size(px(12.5)).font_weight(FontWeight::MEDIUM).child(sel("offline-title", format!("Studio bridge not reachable at {}", self.api.base()))))
                        .child(
                            div()
                                .text_size(px(12.))
                                .text_color(p.muted)
                                .child(sel("offline-desc", "Run this in the Remote Admin console of the local 7777 server. Edits stay here until it connects.")),
                        ),
                )
                .child(tag(p, cmd))
                .child(
                    button("copy-start")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::Copy)
                        .tooltip("Copy command")
                        .on_click(cx.listener(move |this, _, window, cx| this.copy(cmd.to_string(), "Command", window, cx))),
                )
                .into_any_element(),
        )
    }
}

impl Render for StudioView {
    fn render(&mut self, window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        let p = palette(cx);
        if self.playing {
            self.time = self.clock_time();
            if !self.scene.looping && self.time >= self.scene.duration {
                self.stop_local();
            }
            self.follow_playhead();
            window.request_animation_frame();
        }
        self.ensure_inspector(window, cx);
        self.ensure_waves(cx);

        let center = v_flex()
            .flex_1()
            .min_w_0()
            .h_full()
            .children(self.render_offline(&p, cx))
            .when(self.prefs.viewport, |d| {
                d.child(self.render_viewport(&p, cx))
                    .child(self.render_splitter(&p, cx))
            })
            .child(
                v_flex()
                    .when(self.prefs.viewport, |d| {
                        d.h(px(self.prefs.timeline_h)).flex_shrink_0()
                    })
                    .when(!self.prefs.viewport, |d| d.flex_1().min_h_0())
                    .child(self.render_transport(&p, cx))
                    .child(self.render_timeline(&p, cx)),
            );

        root(&p, &self.focus)
            .key_context("Studio")
            .on_key_down(cx.listener(Self::on_key))
            .on_mouse_move(cx.listener(Self::on_drag_move))
            .on_mouse_up(MouseButton::Left, cx.listener(Self::on_drag_end))
            .when(matches!(self.drag, Some(Drag::Split { .. })), |d| {
                d.cursor_row_resize()
            })
            .when(
                matches!(self.drag, Some(Drag::Item { moved: true, .. })),
                |d| d.cursor_ew_resize(),
            )
            .child(self.render_titlebar(&p, cx))
            .child(
                h_flex()
                    .flex_1()
                    .min_h_0()
                    .w_full()
                    .when(self.prefs.sidebar, |d| d.child(self.render_sidebar(&p, cx)))
                    .child(center)
                    .child(self.render_inspector(&p, window, cx)),
            )
    }
}

/// The last key exactly at `t` (to half a millisecond), if any.
fn key_at(keys: &[TransformKey], t: f32) -> Option<u64> {
    keys.iter()
        .rev()
        .find(|k| (k.time - t).abs() < 5e-4)
        .map(|k| k.uid)
}

/// Writes a capture into the selected item's position (and rotation, room). An actor key keeps
/// its facing unless it changes rooms.
fn set_pose(s: &mut Scene, sel: &Sel, c: &Capture, actor_key: bool) -> bool {
    let room_ref = c
        .room_ref
        .clone()
        .map(|r| s.merge_room_ref(r))
        .unwrap_or_default();
    let (pos, rot, room, room_id): (&mut Vec3, Option<&mut Euler>, &mut String, &mut String) =
        match sel {
            Sel::CameraKey(u) => match s.camera_keys.iter_mut().find(|k| k.uid == *u) {
                Some(k) => (
                    &mut k.position,
                    Some(&mut k.rotation),
                    &mut k.room,
                    &mut k.room_ref,
                ),
                None => return false,
            },
            Sel::ActorKey(a, u) => match s
                .actor_mut(a)
                .and_then(|a| a.keys.iter_mut().find(|k| k.uid == *u))
            {
                Some(k) => (
                    &mut k.position,
                    Some(&mut k.rotation),
                    &mut k.room,
                    &mut k.room_ref,
                ),
                None => return false,
            },
            Sel::LightKey(l, u) => match s
                .light_mut(l)
                .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
            {
                Some(k) => (&mut k.position, None, &mut k.room, &mut k.room_ref),
                None => return false,
            },
            Sel::Event(u) => match s.events.iter_mut().find(|e| e.uid == *u) {
                Some(e) => (
                    &mut e.position,
                    Some(&mut e.rotation),
                    &mut e.room,
                    &mut e.room_ref,
                ),
                None => return false,
            },
            Sel::Audio(u) => match s.audio.iter_mut().find(|a| a.uid == *u) {
                Some(a) => (&mut a.position, None, &mut a.room, &mut a.room_ref),
                None => return false,
            },
            _ => return false,
        };
    let moved_room = *room != c.room;
    *pos = c.position;
    if let Some(r) = rot
        && (!actor_key || moved_room)
    {
        *r = c.rotation;
    }
    *room = c.room.clone();
    *room_id = room_ref;
    true
}
