//! Transport bar, toolbar and the multi-track timeline.
//!
//! Reading the camera row: a gray block is a still shot (the previous key holds), a thin line is
//! movement, and a tall bar marks a cut. A key's shape is how it is entered: ● Smooth, ■ Linear,
//! ▍ Cut.

use gpui_kit::base::Selectable as _;
use gpui_kit::component::{Sizable as _, button::ButtonVariants as _, h_flex, v_flex};
use gpui_kit::prelude::*;
use gpui_kit::*;
use meow_ui::prelude::*;

use super::{AUTO_STEPS, ContextMenu, Drag, SNAP_STEPS, StudioView, Wave, wheel_scale};
use crate::model::{
    AudioCue, Blend, LightKey, Segment, TransformKey, fmt_num, fmt_time, parse_time, segments,
};
use crate::selection::Sel;

pub const HEADER_W: f32 = 184.;
/// Left padding inside a lane so a key at 0 s is not clipped.
pub const PAD: f32 = 14.;
const RULER_H: f32 = 26.;
const CAMERA_H: f32 = 40.;
const ACTOR_H: f32 = 52.;
const LIGHT_H: f32 = 40.;
const CUE_H: f32 = 38.;
const AUDIO_H: f32 = 46.;
/// Waveform resolution requested from the bridge.
pub const WAVE_PPS: u32 = 40;

/// Seconds between labelled ruler ticks so labels stay ~70 px apart.
fn tick_step(zoom: f32) -> f32 {
    const STEPS: [f32; 12] = [0.02, 0.05, 0.1, 0.25, 0.5, 1., 2., 5., 10., 15., 30., 60.];
    STEPS.into_iter().find(|s| s * zoom >= 70.).unwrap_or(120.)
}

fn short_path(path: &str) -> String {
    path.rsplit(['/', '\\']).next().unwrap_or(path).to_string()
}

impl StudioView {
    /// Lane-local x of time `t`.
    pub fn time_x(&self, t: f32) -> f32 {
        PAD + t * self.prefs.zoom - self.scroll_x
    }

    pub fn x_to_time(&self, window_x: f32) -> f32 {
        let (left, _) = self.lanes.get();
        ((window_x - left - PAD + self.scroll_x) / self.prefs.zoom).max(0.)
    }

    fn max_scroll(&self) -> f32 {
        let (_, w) = self.lanes.get();
        (PAD * 2. + self.scene.duration * self.prefs.zoom + 80. - w).max(0.)
    }

    pub fn set_scroll(&mut self, x: f32) {
        self.scroll_x = x.clamp(0., self.max_scroll());
    }

    /// Zooms around `anchor` (lane-local x), or around the playhead.
    pub fn zoom_by(&mut self, factor: f32, anchor: Option<f32>, cx: &mut Context<Self>) {
        let (_, w) = self.lanes.get();
        let local = anchor.unwrap_or_else(|| self.time_x(self.time).clamp(0., w));
        let t = (local - PAD + self.scroll_x) / self.prefs.zoom;
        self.prefs.zoom = (self.prefs.zoom * factor).clamp(8., 2000.);
        self.set_scroll(PAD + t * self.prefs.zoom - local);
        self.save_prefs();
        cx.notify();
    }

    pub fn fit(&mut self, cx: &mut Context<Self>) {
        let (_, w) = self.lanes.get();
        self.prefs.zoom = ((w - PAD * 2. - 24.) / self.scene.duration.max(1.)).clamp(8., 2000.);
        self.scroll_x = 0.;
        self.save_prefs();
        cx.notify();
    }

    /// Pages the timeline so the playhead stays visible during playback.
    pub fn follow_playhead(&mut self) {
        let (_, w) = self.lanes.get();
        let x = self.time_x(self.time);
        if x > w - 32. || x < 0. {
            self.set_scroll(self.time * self.prefs.zoom - w * 0.2);
        }
    }

    fn begin_seek(&mut self, ev: &MouseDownEvent, window: &mut Window, cx: &mut Context<Self>) {
        self.context_menu = None;
        self.focus_root(window, cx);
        let t = self.drop_time(
            self.x_to_time(ev.position.x.as_f32()),
            None,
            false,
            ev.modifiers.alt,
        );
        self.drag = Some(Drag::Seek);
        self.seek(t, cx);
    }

    fn begin_pan(&mut self, ev: &MouseDownEvent, window: &mut Window, cx: &mut Context<Self>) {
        self.context_menu = None;
        self.focus_root(window, cx);
        self.drag = Some(Drag::Pan {
            start_x: ev.position.x.as_f32(),
            start_scroll: self.scroll_x,
        });
        cx.notify();
    }

    fn open_lane_menu(&mut self, ev: &MouseDownEvent, window: &mut Window, cx: &mut Context<Self>) {
        cx.stop_propagation();
        self.focus_root(window, cx);
        let t = self.drop_time(
            self.x_to_time(ev.position.x.as_f32()),
            None,
            false,
            ev.modifiers.alt,
        );
        self.seek(t, cx);
        self.context_menu = Some(ContextMenu {
            x: ev.position.x.as_f32(),
            y: ev.position.y.as_f32(),
            time: t,
            target: None,
        });
        cx.notify();
    }

    fn open_item_menu(
        &mut self,
        sel: Sel,
        ev: &MouseDownEvent,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        cx.stop_propagation();
        self.focus_root(window, cx);
        let t = sel.time(&self.scene).unwrap_or(self.time);
        if !self.selected(&sel) {
            self.select(sel.clone(), cx);
        }
        self.seek(t, cx);
        self.context_menu = Some(ContextMenu {
            x: ev.position.x.as_f32(),
            y: ev.position.y.as_f32(),
            time: t,
            target: Some(sel),
        });
        cx.notify();
    }

    fn begin_lane(&mut self, ev: &MouseDownEvent, window: &mut Window, cx: &mut Context<Self>) {
        if ev.modifiers.shift {
            self.focus_root(window, cx);
            let x = ev.position.x.as_f32();
            let y = ev.position.y.as_f32();
            self.drag = Some(Drag::Box { x0: x, y0: y, x, y });
            cx.notify();
        } else {
            self.begin_seek(ev, window, cx);
        }
    }

    /// Scrolls so `t` is on screen (with some room on both sides).
    pub fn ensure_visible(&mut self, t: f32) {
        let (_, w) = self.lanes.get();
        let x = self.time_x(t);
        if x < 24. || x > w - 32. {
            self.set_scroll(t * self.prefs.zoom - w * 0.3);
        }
    }

    /// While dragging near a lane edge, scrolls the timeline under the pointer.
    pub fn edge_scroll(&mut self, window_x: f32) {
        let (left, w) = self.lanes.get();
        let (lo, hi) = (left + 28., left + w - 28.);
        if window_x < lo {
            self.set_scroll(self.scroll_x - (lo - window_x).min(48.));
        } else if window_x > hi {
            self.set_scroll(self.scroll_x + (window_x - hi).min(48.));
        }
    }

    /// Turns the timecode into a field: type `12.5` or `0:12.5`, Enter to jump there.
    pub fn start_time_edit(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        use gpui_kit::component::input::{InputEvent, InputState};
        let current = fmt_num(self.time);
        let st = cx.new(|cx| InputState::new(window, cx).default_value(current));
        let sub = cx.subscribe_in(
            &st,
            window,
            |this, st, ev: &InputEvent, window, cx| match ev {
                InputEvent::PressEnter { .. } => {
                    let text = st.read(cx).value().to_string();
                    this.time_edit = None;
                    this.focus_root(window, cx);
                    match parse_time(&text) {
                        Some(t) => this.seek(t, cx),
                        None => this.toast("Type seconds (12.5) or m:ss (0:12.5)", window, cx),
                    }
                }
                InputEvent::Blur => {
                    this.time_edit = None;
                    cx.notify();
                }
                _ => {}
            },
        );
        st.update(cx, |s, cx| {
            s.focus(window, cx);
            s.select_all(window, cx);
        });
        self.time_edit = Some((st, sub));
        cx.notify();
    }

    /// Asks the bridge for the waveform of every clip on the audio track once.
    pub fn ensure_waves(&mut self, cx: &mut Context<Self>) {
        if !self.online {
            return;
        }
        let missing: Vec<String> = self
            .scene
            .audio
            .iter()
            .map(|a| a.clip_path.clone())
            .filter(|c| !c.is_empty() && !self.waves.contains_key(c))
            .collect();
        for clip in missing {
            self.waves.insert(clip.clone(), Wave::Loading);
            let api = self.api.clone();
            let c = clip.clone();
            let task = cx
                .background_executor()
                .spawn(async move { api.waveform(&c, WAVE_PPS) });
            cx.spawn(async move |this, cx| {
                let r = task.await;
                let _ = this.update(cx, |this, cx| {
                    this.waves
                        .insert(clip, r.map(Wave::Ready).unwrap_or(Wave::Failed));
                    cx.notify();
                });
            })
            .detach();
        }
    }

    /// The clip length of a cue, once its waveform is known.
    pub fn clip_length(&self, clip: &str) -> Option<f32> {
        match self.waves.get(clip) {
            Some(Wave::Ready(w)) if w.duration > 0. => Some(w.duration),
            _ => None,
        }
    }

    fn begin_item(
        &mut self,
        sel: Sel,
        ev: &MouseDownEvent,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        cx.stop_propagation();
        self.context_menu = None;
        self.focus_root(window, cx);
        let Some(t) = sel.time(&self.scene) else {
            return;
        };
        if ev.click_count >= 2 {
            self.select(sel.clone(), cx);
            self.seek(t, cx);
            if matches!(
                sel,
                Sel::CameraKey(_)
                    | Sel::ActorKey(..)
                    | Sel::LightKey(..)
                    | Sel::Event(_)
                    | Sel::Audio(_)
            ) {
                self.teleport_and_fly(sel, false, window, cx);
            }
            return;
        }
        if ev.modifiers.control || ev.modifiers.shift {
            if self.selected(&sel) {
                let items = self
                    .selected_items()
                    .into_iter()
                    .filter(|i| *i != sel)
                    .collect();
                self.set_group(items, cx);
                return;
            }
            let mut items = self.selected_items();
            items.push(sel.clone());
            self.set_group(items, cx);
        } else if !self.selected(&sel) {
            self.select(sel.clone(), cx);
        } else if self.sel != sel {
            let mut items = self.selected_items();
            items.retain(|i| *i != sel);
            items.push(sel.clone());
            self.set_group(items, cx);
        }
        self.seek(t, cx);
        let originals = self
            .selected_items()
            .into_iter()
            .filter_map(|i| i.time(&self.scene).map(|t| (i, t)))
            .collect();
        self.drag = Some(Drag::Item {
            sel,
            start_x: ev.position.x.as_f32(),
            start_t: t,
            start_scroll: self.scroll_x,
            moved: false,
            originals,
        });
    }

    fn on_wheel(&mut self, ev: &ScrollEvent, _: &mut Window, cx: &mut Context<Self>) {
        self.note_scroll();
        let d = ev.delta.pixel_delta(px(24.));
        let (dx, dy) = (d.x.as_f32(), d.y.as_f32());
        if ev.modifiers.control {
            let (left, _) = self.lanes.get();
            let anchor = ev.position.x.as_f32() - left;
            self.zoom_by(if dy > 0. { 1.15 } else { 1. / 1.15 }, Some(anchor), cx);
            cx.stop_propagation();
        } else if ev.modifiers.shift || dx.abs() > dy.abs() {
            let delta = if dx.abs() > dy.abs() { dx } else { dy };
            self.set_scroll(self.scroll_x - delta);
            cx.notify();
            cx.stop_propagation();
        }
    }

    /// The wheel over an item that lasts (an audio cue, a Hint…): up makes it longer by the grid
    /// step, Alt finer. Ctrl and Shift keep zooming and scrolling the timeline.
    fn wheel_length(&mut self, sel: &Sel, ev: &ScrollEvent, cx: &mut Context<Self>) {
        let m = &ev.modifiers;
        let d = ev.delta.pixel_delta(px(24.));
        if m.control || m.shift || d.x.abs() > d.y.abs() {
            return;
        }
        let Some(steps) = self.wheel_steps(ev) else {
            return;
        };
        cx.stop_propagation();
        if steps == 0. {
            return;
        }
        let d = steps * self.snap_step() * wheel_scale(m);
        let tag = format!("length:{sel:?}");
        match *sel {
            Sel::Event(u) => {
                self.edit(Some(&tag), cx, |s| {
                    let Some(e) = s.events.iter_mut().find(|e| e.uid == u) else {
                        return false;
                    };
                    let Some(span) = e.span() else { return false };
                    // Broadcasts last whole seconds.
                    let d = if e.kind == "Broadcast" {
                        d.signum() * d.abs().max(1.)
                    } else {
                        d
                    };
                    e.set_span(span + d);
                    true
                });
            }
            Sel::Audio(u) => {
                let Some(a) = self.scene.audio.iter().find(|a| a.uid == u) else {
                    return;
                };
                let (natural, end) = self.audio_end(a);
                let known = a.looping || self.clip_length(&a.clip_path).is_some();
                let new = ((end + d).max(a.time + 0.05) * 1000.).round() / 1000.;
                // Running to the natural end needs no stop time.
                let stop = if known && new >= natural - 1e-3 {
                    None
                } else {
                    Some(new)
                };
                self.edit(Some(&tag), cx, |s| {
                    s.audio
                        .iter_mut()
                        .find(|a| a.uid == u)
                        .map(|a| a.stop_at = stop)
                        .is_some()
                });
            }
            _ => {}
        }
    }

    /// Where an audio cue would end on its own, and where it ends with its stop time.
    pub fn audio_end(&self, a: &AudioCue) -> (f32, f32) {
        let natural = match (a.looping, self.clip_length(&a.clip_path)) {
            (true, _) => self.scene.duration.max(a.time + 1.),
            (false, Some(l)) => a.time + l,
            (false, None) => a.time + 4.,
        };
        (
            natural,
            a.stop_at
                .map_or(natural, |stop| stop.min(natural).max(a.time + 0.05)),
        )
    }

    // ── transport ──────────────────────────────────────────────────────────────────────────

    pub fn render_transport(
        &self,
        p: &Palette,
        cx: &mut Context<Self>,
    ) -> impl IntoElement + use<> {
        let online = self.online;
        let dirty = self.dirty();
        let saving = self.busy == Some("Saving…");
        let has_cam = !self.scene.camera_keys.is_empty();

        let top = h_flex()
            .h(px(44.))
            .px_3()
            .gap_2()
            .items_center()
            .flex_shrink_0()
            .border_t_1()
            .border_b_1()
            .border_color(p.border)
            .bg(p.surface)
            .child(disable(
                button("play")
                    .primary()
                    .small()
                    .icon(if self.playing {
                        Lucide::Pause
                    } else {
                        Lucide::Play
                    })
                    .label(if self.playing { "Pause" } else { "Play" })
                    .tooltip("Play from the playhead (Space)")
                    .on_click(cx.listener(|this, _, window, cx| this.toggle_play(window, cx))),
                !online,
            ))
            .child(disable(
                button("stop")
                    .outline()
                    .small()
                    .icon(Lucide::Square)
                    .tooltip("Stop and remove preview dummies")
                    .on_click(cx.listener(|this, _, window, cx| this.stop(window, cx))),
                !online,
            ))
            .child(
                h_flex()
                    .ml_2()
                    .gap_1()
                    .items_baseline()
                    .font_family(FONT_MONO)
                    .child(match &self.time_edit {
                        Some((st, _)) => div()
                            .w(px(110.))
                            .child(gpui_kit::component::input::Input::new(st).small())
                            .into_any_element(),
                        None => div()
                            .id("timecode")
                            .px_1()
                            .rounded(px(5.))
                            .cursor_text()
                            .hover({
                                let h = p.hover;
                                move |s| s.bg(h)
                            })
                            .text_size(px(17.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(p.fg)
                            .child(fmt_time(self.time))
                            .tooltip(|window, cx| {
                                gpui_kit::component::tooltip::Tooltip::new(
                                    "Click (or T) to type a time",
                                )
                                .build(window, cx)
                            })
                            .on_click(
                                cx.listener(|this, _, window, cx| this.start_time_edit(window, cx)),
                            )
                            .into_any_element(),
                    })
                    .child(
                        div()
                            .text_size(px(12.))
                            .text_color(p.faint)
                            .child(format!("/ {}", fmt_time(self.scene.duration))),
                    ),
            )
            .child(div().flex_1())
            .when_some(self.live_error.clone().filter(|_| online), |d, e| {
                d.child(
                    h_flex()
                        .gap_1p5()
                        .items_center()
                        .max_w(px(260.))
                        .child(dot(p.red))
                        .child(
                            div()
                                .text_size(px(11.5))
                                .text_color(p.red)
                                .truncate()
                                .child(e),
                        ),
                )
            })
            .child(disable(
                button("undo")
                    .ghost()
                    .small()
                    .icon(Lucide::Undo2)
                    .tooltip("Undo (Ctrl+Z)")
                    .on_click(cx.listener(|this, _, window, cx| this.undo(window, cx))),
                !self.history.can_undo(),
            ))
            .child(disable(
                button("redo")
                    .ghost()
                    .small()
                    .icon(Lucide::Redo2)
                    .tooltip("Redo (Ctrl+Shift+Z)")
                    .on_click(cx.listener(|this, _, window, cx| this.redo(window, cx))),
                !self.history.can_redo(),
            ))
            .child(disable(
                button("save")
                    .outline()
                    .small()
                    .icon(Lucide::Save)
                    .label(if saving {
                        "Saving…"
                    } else if dirty {
                        "Save •"
                    } else {
                        "Saved"
                    })
                    .tooltip("Save to animations/<name>.scene.json (Ctrl+S)")
                    .on_click(cx.listener(|this, _, window, cx| this.save(false, window, cx))),
                !online || saving,
            ));

        let snap = self.prefs.snap;
        // K / C / H (and R for actors) act on the armed track: the camera, or the selected actor.
        let actor = self
            .armed_actor()
            .map(|a| (a.name.clone(), !a.keys.is_empty()));
        let (key_tip, cut_tip, hold_tip) = match &actor {
            Some(_) => (
                "Walk to the floor you aim at in game, arriving at the playhead (K)",
                "Jump to the floor you aim at, at the playhead (C)",
                "Stand still until the playhead (H)",
            ),
            None => (
                "Key from the game camera at the playhead (K) — moves smoothly into it",
                "Cut to the game camera at the playhead (C) — the previous shot holds until here",
                "Hold the current shot until the playhead (H), then move on to the next key",
            ),
        };
        let can_hold = actor.as_ref().map_or(has_cam, |(_, keys)| *keys);
        let rec = self.rec.as_ref().map(|r| r.rolling);
        let target = h_flex()
            .id("keys-target")
            .h(px(24.))
            .pl_2()
            .pr(px(if actor.is_some() { 2. } else { 8. }))
            .gap_1p5()
            .items_center()
            .rounded(px(6.))
            .border_1()
            .border_color(p.border_strong)
            .bg(p.surface_2)
            .tooltip(|w, cx| {
                gpui_kit::component::tooltip::Tooltip::new(
                    "K / C / H work on this track. Click a track header to switch.",
                )
                .build(w, cx)
            })
            .child(icon_sm(
                if actor.is_some() {
                    Lucide::PersonStanding
                } else {
                    Lucide::Video
                },
                p.fg,
            ))
            .child(
                div()
                    .max_w(px(140.))
                    .truncate()
                    .text_size(px(12.))
                    .font_weight(FontWeight::MEDIUM)
                    .text_color(p.fg)
                    .child(
                        actor
                            .as_ref()
                            .map_or("Camera".to_string(), |(n, _)| n.clone()),
                    ),
            )
            .when(actor.is_some(), |d| {
                d.child(
                    button("target-camera")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::X)
                        .tooltip("Back to the camera")
                        .on_click(cx.listener(|this, _, _, cx| this.arm_camera(cx))),
                )
            });
        let tools = h_flex()
            .h(px(38.))
            .px_3()
            .gap_1p5()
            .items_center()
            .flex_shrink_0()
            .border_b_1()
            .border_color(p.border)
            .child(target)
            .child(disable(
                button("cam-key")
                    .outline()
                    .xsmall()
                    .icon(if actor.is_some() { Lucide::Footprints } else { Lucide::Camera })
                    .label("Key")
                    .tooltip(key_tip)
                    .on_click(cx.listener(|this, _, window, cx| this.key_here(Blend::Smooth, window, cx))),
                !online,
            ))
            .child(disable(
                button("cam-cut")
                    .outline()
                    .xsmall()
                    .icon(Lucide::Scissors)
                    .label("Cut")
                    .tooltip(cut_tip)
                    .on_click(cx.listener(|this, _, window, cx| this.key_here(Blend::Cut, window, cx))),
                !online,
            ))
            .child(disable(
                button("cam-hold")
                    .outline()
                    .xsmall()
                    .icon(Lucide::Timer)
                    .label("Hold")
                    .tooltip(hold_tip)
                    .on_click(cx.listener(|this, _, window, cx| this.hold_here(window, cx))),
                !can_hold,
            ))
            .when(actor.is_some(), |d| {
                let label = match rec {
                    None => "Rec",
                    Some(false) => "Move in game…",
                    Some(true) => "Stop",
                };
                d.child(disable(
                    button("rec")
                        .when(rec.is_some(), |b| b.danger())
                        .when(rec.is_none(), |b| b.outline())
                        .xsmall()
                        .icon(Lucide::CircleDot)
                        .label(label)
                        .tooltip("Record its path (R): the scene plays from the playhead once you move in game, and your walk becomes its keys. R again stops.")
                        .on_click(cx.listener(|this, _, window, cx| this.toggle_record(window, cx))),
                    !online,
                ))
            })
            .child(div().w(px(1.)).h(px(18.)).mx_1().bg(p.border))
            .child(
                choice(p, "cam-preview", "Preview", self.prefs.cam_preview).on_click(cx.listener(|this, _, _, cx| {
                    this.prefs.cam_preview = true;
                    this.save_prefs();
                    this.push_live(cx);
                    this.push_bridge_state(Some("<color=#55dd77>🎥 Camera Preview</color>".into()), cx);
                    cx.notify();
                })),
            )
            .child(
                choice(p, "cam-free", "Fly free", !self.prefs.cam_preview).on_click(cx.listener(|this, _, _, cx| {
                    this.prefs.cam_preview = false;
                    this.save_prefs();
                    this.push_bridge_state(Some("<color=#8fdcff>✈ Fly Free</color>".into()), cx);
                    cx.notify();
                })),
            )
            .child(div().w(px(1.)).h(px(18.)).mx_1().bg(p.border))
            .child(
                button("remote-toggle")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::PlugZap)
                    .label(if self.prefs.remote_control { "Remote ON" } else { "Remote" })
                    .when(self.prefs.remote_control, |b| b.selected(true))
                    .tooltip("In-game keybinds while SCP:SL is focused: K=Key, G=Cut, Y=Hold, MidClick=Play/Stop Rec, ←→=Seek, V=Preview/Fly")
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.prefs.remote_control = !this.prefs.remote_control;
                        this.save_prefs();
                        this.push_bridge_state(None, cx);
                        cx.notify();
                    })),
            )
            .child(
                button("auto-step")
                    .ghost()
                    .xsmall()
                    .label(if self.prefs.auto_step > 0. {
                        format!("+{}s", fmt_num(self.prefs.auto_step))
                    } else {
                        "Auto off".to_string()
                    })
                    .when(self.prefs.auto_step > 0., |b| b.selected(true))
                    .tooltip("Auto-advance playhead after in-game capture (and Shift+K/C) — click to cycle")
                    .on_click(cx.listener(|this, _, _, cx| {
                        let cur = this.prefs.auto_step;
                        let i = AUTO_STEPS
                            .iter()
                            .position(|s| (s - cur).abs() < 1e-4)
                            .map_or(2, |i| (i + 1) % AUTO_STEPS.len());
                        this.prefs.auto_step = AUTO_STEPS[i];
                        this.save_prefs();
                        this.push_bridge_state(None, cx);
                        cx.notify();
                    })),
            )
            .child(div().flex_1())
            .child(
                h_flex()
                    .gap_1p5()
                    .items_center()
                    .child(
                        switch("live")
                            .small()
                            .checked(self.prefs.live)
                            .on_click(cx.listener(|this, on: &bool, _, cx| {
                                this.prefs.live = *on;
                                this.save_prefs();
                                this.push_live(cx);
                                cx.notify();
                            })),
                    )
                    .child(div().text_size(px(12.)).text_color(p.muted).child("Live")),
            )
            .child(div().w(px(1.)).h(px(18.)).mx_1().bg(p.border))
            .child(
                button("snap")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::Magnet)
                    .when(snap, |b| b.selected(true))
                    .tooltip(if snap { "Snapping on: grid and other items (hold Alt to drag freely)" } else { "Snapping off" })
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.prefs.snap = !this.prefs.snap;
                        this.save_prefs();
                        cx.notify();
                    })),
            )
            .child(
                button("snap-step")
                    .ghost()
                    .xsmall()
                    .label(format!("{}s", fmt_num(self.snap_step())))
                    .tooltip("Grid step — click for the next size")
                    .on_click(cx.listener(|this, _, _, cx| {
                        let cur = this.snap_step();
                        let i = SNAP_STEPS.iter().position(|s| (s - cur).abs() < 1e-4).map_or(2, |i| (i + 1) % SNAP_STEPS.len());
                        this.prefs.snap_step = SNAP_STEPS[i];
                        this.prefs.snap = true;
                        this.save_prefs();
                        cx.notify();
                    })),
            )
            .child(button("zoom-out").ghost().xsmall().icon(Lucide::ZoomOut).tooltip("Zoom out (-, Ctrl+wheel)").on_click(cx.listener(|this, _, _, cx| this.zoom_by(0.8, None, cx))))
            .child(button("zoom-in").ghost().xsmall().icon(Lucide::ZoomIn).tooltip("Zoom in (=, Ctrl+wheel)").on_click(cx.listener(|this, _, _, cx| this.zoom_by(1.25, None, cx))))
            .child(button("zoom-fit").ghost().xsmall().icon(Lucide::Maximize2).tooltip("Fit the scene (F)").on_click(cx.listener(|this, _, _, cx| this.fit(cx))));

        v_flex().flex_shrink_0().child(top).child(tools)
    }

    // ── timeline ───────────────────────────────────────────────────────────────────────────

    pub fn render_timeline(&self, p: &Palette, cx: &mut Context<Self>) -> impl IntoElement + use<> {
        self.box_rows.borrow_mut().clear();
        let zoom = self.prefs.zoom;
        let (_, lane_w) = self.lanes.get();
        let t0 = (self.scroll_x - PAD) / zoom;
        let t1 = t0 + lane_w / zoom + 1.;
        let step = tick_step(zoom);
        let minor = step
            / if step >= 1. && step.fract() == 0. && (step as i32) % 5 == 0 {
                5.
            } else {
                2.
            };

        // Major tick times in view (also drawn faintly in every lane).
        let mut majors = Vec::new();
        let mut t = (t0.max(0.) / step).floor() * step;
        while t <= t1.min(self.scene.duration + step) {
            majors.push(t);
            t += step;
        }

        let lanes_cell = self.lanes.clone();
        let mut ruler = div()
            .id("ruler")
            .relative()
            .flex_1()
            .h_full()
            .overflow_hidden()
            .cursor_pointer()
            .child(
                canvas(
                    move |bounds, _, _| {
                        lanes_cell.set((bounds.origin.x.as_f32(), bounds.size.width.as_f32()))
                    },
                    |_, _, _, _| {},
                )
                .absolute()
                .size_full(),
            )
            .on_mouse_down(MouseButton::Left, cx.listener(Self::begin_seek))
            .on_mouse_down(MouseButton::Middle, cx.listener(Self::begin_pan))
            .on_scroll(cx.listener(Self::on_wheel));
        let mut m = (t0.max(0.) / minor).floor() * minor;
        while m <= t1.min(self.scene.duration) {
            let x = self.time_x(m);
            let is_major = ((m / step).round() * step - m).abs() < 1e-3;
            ruler = ruler.child(
                div()
                    .absolute()
                    .left(px(x))
                    .bottom_0()
                    .w(px(1.))
                    .h(px(if is_major { 9. } else { 5. }))
                    .bg(if is_major { p.faint } else { p.border_strong }),
            );
            if is_major {
                let label = if step < 0.1 {
                    format!("{m:.2}s")
                } else if step < 1. {
                    format!("{m:.1}s")
                } else {
                    format!("{m:.0}s")
                };
                ruler = ruler.child(
                    div()
                        .absolute()
                        .left(px(x + 4.))
                        .top(px(4.))
                        .text_size(px(11.))
                        .font_family(FONT_MONO)
                        .text_color(p.faint)
                        .child(label),
                );
            }
            m += minor;
        }
        let end_x = self.time_x(self.scene.duration);
        ruler = ruler.child(
            div()
                .absolute()
                .left(px(end_x))
                .top_0()
                .bottom_0()
                .right(px(-4000.))
                .bg(p.surface_2),
        );
        for marker in &self.scene.markers {
            let uid = marker.uid;
            let t = marker.time;
            ruler = ruler.child(
                div()
                    .id(("ruler-marker", uid))
                    .absolute()
                    .left(px(self.time_x(t)))
                    .top_0()
                    .max_w(px(100.))
                    .text_size(px(10.))
                    .text_color(if self.sel == Sel::Marker(uid) {
                        p.blue
                    } else {
                        p.fg
                    })
                    .bg(p.surface_2)
                    .cursor_pointer()
                    .truncate()
                    .child(format!("⚑ {}", marker.label))
                    .on_mouse_down(
                        MouseButton::Left,
                        cx.listener(move |this, _, window, cx| {
                            cx.stop_propagation();
                            this.focus_root(window, cx);
                            this.select(Sel::Marker(uid), cx);
                            this.seek(t, cx);
                        }),
                    ),
            );
        }
        let head_x = self.time_x(self.time);
        ruler = ruler
            .child(
                div()
                    .absolute()
                    .left(px(head_x - 5.))
                    .bottom_0()
                    .w(px(11.))
                    .h(px(8.))
                    .rounded(px(2.))
                    .bg(p.fg),
            )
            .child(
                div()
                    .absolute()
                    .left(px(head_x))
                    .top(px(6.))
                    .bottom_0()
                    .w(px(1.))
                    .bg(p.fg),
            );

        let ruler_row = h_flex()
            .h(px(RULER_H))
            .flex_shrink_0()
            .border_b_1()
            .border_color(p.border)
            .bg(p.surface)
            .child(
                h_flex()
                    .w(px(HEADER_W))
                    .h_full()
                    .flex_shrink_0()
                    .px_3()
                    .items_center()
                    .justify_between()
                    .border_r_1()
                    .border_color(p.border)
                    .child(eyebrow(p, "Tracks"))
                    .child(
                        div()
                            .text_size(px(11.))
                            .font_family(FONT_MONO)
                            .text_color(p.faint)
                            .child(format!("{} items", self.scene.item_count())),
                    ),
            )
            .child(ruler);

        // Rows.
        let mut rows: Vec<AnyElement> = Vec::new();
        let sel = self.sel.clone();

        // Camera.
        {
            let keys = &self.scene.camera_keys;
            let mut items = self.transform_items(p, keys, CAMERA_H / 2., Sel::CameraKey, cx);
            if keys.is_empty() {
                items.push(
                    div()
                        .absolute()
                        .left(px(PAD + 4.))
                        .top(px(12.))
                        .text_size(px(12.))
                        .text_color(p.faint)
                        .child("Fly to a shot in game, then press K (smooth) or C (cut)")
                        .into_any_element(),
                );
            }
            let header = self
                .track_header(
                    p,
                    "hdr-camera",
                    Lucide::Video,
                    "Camera",
                    self.issue_subtitle(
                        p,
                        format!("{} keys", keys.len()),
                        keys.iter().map(|k| Sel::CameraKey(k.uid)),
                    ),
                    false,
                    CAMERA_H,
                )
                .cursor_pointer()
                .when(self.armed_actor().is_none(), |d| d.child(armed_bar(p)))
                .on_click(cx.listener(|this, _, window, cx| {
                    this.focus_root(window, cx);
                    this.arm_camera(cx);
                }))
                .child(self.add_button(
                    "add-cam",
                    "Key from the game camera (K)",
                    cx.listener(|this, _, window, cx| {
                        this.add_camera_key(Blend::Smooth, window, cx)
                    }),
                ));
            rows.push(
                self.row(
                    p,
                    "row-camera",
                    "camera".into(),
                    self.scene
                        .camera_keys
                        .iter()
                        .map(|k| Sel::CameraKey(k.uid))
                        .collect(),
                    header,
                    CAMERA_H,
                    &majors,
                    items,
                    cx,
                ),
            );
        }

        // Actors.
        for (i, a) in self.scene.actors.iter().enumerate() {
            let id = a.id.clone();
            let mut items = {
                let id = id.clone();
                self.transform_items(p, &a.keys, 15., move |u| Sel::ActorKey(id.clone(), u), cx)
            };
            for pin in &a.actions {
                let s = Sel::ActorAction(id.clone(), pin.uid);
                let selected = self.selected(&s);
                let x = self.time_x(pin.time);
                items.push(
                    h_flex()
                        .id(("pin", pin.uid))
                        .absolute()
                        .left(px(x))
                        .top(px(29.))
                        .h(px(18.))
                        .max_w(px(170.))
                        .px_1p5()
                        .gap_1()
                        .items_center()
                        .rounded(px(5.))
                        .border_1()
                        .border_color(if selected { p.blue } else { p.border_strong })
                        .bg(p.surface_2)
                        .cursor_pointer()
                        .child(dot(p.amber).size(px(6.)))
                        .child(
                            div()
                                .text_size(px(11.))
                                .font_family(FONT_MONO)
                                .text_color(p.fg_2)
                                .truncate()
                                .child(pin.chip_label()),
                        )
                        .on_mouse_down(
                            MouseButton::Left,
                            cx.listener({
                                let s = s.clone();
                                move |this, ev, window, cx| {
                                    this.begin_item(s.clone(), ev, window, cx)
                                }
                            }),
                        )
                        .on_mouse_down(
                            MouseButton::Right,
                            cx.listener(move |this, ev, window, cx| {
                                this.open_item_menu(s.clone(), ev, window, cx)
                            }),
                        )
                        .into_any_element(),
                );
            }
            if a.keys.is_empty() {
                items.push(
                    div()
                        .absolute()
                        .left(px(PAD + 4.))
                        .top(px(8.))
                        .text_size(px(12.))
                        .text_color(p.faint)
                        .child("Aim at the floor in game and press K, or R to record a walk")
                        .into_any_element(),
                );
            }
            let track_sel = Sel::Actor(id.clone());
            let selected = sel.track_id() == Some(id.as_str());
            let armed = self.armed.as_deref() == Some(id.as_str());
            let add_id = id.clone();
            let rec_id = id.clone();
            let is_rec_this = self.rec.as_ref().is_some_and(|r| r.actor == id);
            let header = self
                .track_header(
                    p,
                    ("hdr-actor", i),
                    Lucide::PersonStanding,
                    &a.name,
                    self.issue_subtitle(
                        p,
                        a.role.clone(),
                        a.keys.iter().map(|k| Sel::ActorKey(id.clone(), k.uid)),
                    ),
                    selected,
                    ACTOR_H,
                )
                .cursor_pointer()
                .when(armed, |d| d.child(armed_bar(p)))
                .on_click(cx.listener(move |this, _, window, cx| {
                    this.focus_root(window, cx);
                    this.select(track_sel.clone(), cx)
                }))
                .child(disable(
                    button(("rec-actor", i))
                        .when(is_rec_this, |b| b.danger())
                        .when(!is_rec_this, |b| b.ghost())
                        .xsmall()
                        .icon(Lucide::CircleDot)
                        .tooltip("Record walk path for this actor (R)")
                        .on_click(cx.listener(move |this, _, window, cx| {
                            cx.stop_propagation();
                            if !is_rec_this {
                                this.select(Sel::Actor(rec_id.clone()), cx);
                            }
                            this.toggle_record(window, cx);
                        })),
                    !self.online,
                ))
                .child(self.add_button(
                    ("add-actor-key", i),
                    "Walk to the floor you aim at, at the playhead (K)",
                    cx.listener(move |this, _, window, cx| {
                        this.add_actor_key(add_id.clone(), Blend::Smooth, window, cx)
                    }),
                ));
            rows.push(
                self.row(
                    p,
                    ("row-actor", i),
                    format!("actor-{i}"),
                    a.keys
                        .iter()
                        .map(|k| Sel::ActorKey(id.clone(), k.uid))
                        .chain(
                            a.actions
                                .iter()
                                .map(|k| Sel::ActorAction(id.clone(), k.uid)),
                        )
                        .collect(),
                    header,
                    ACTOR_H,
                    &majors,
                    items,
                    cx,
                ),
            );
        }

        // Lights.
        for (i, l) in self.scene.lights.iter().enumerate() {
            let id = l.id.clone();
            let items = self.light_items(p, &id, &l.keys, cx);
            let track_sel = Sel::Light(id.clone());
            let selected = sel.track_id() == Some(id.as_str());
            let add_id = id.clone();
            let header = self
                .track_header(
                    p,
                    ("hdr-light", i),
                    Lucide::Lightbulb,
                    &l.name,
                    self.issue_subtitle(
                        p,
                        format!("{} keys", l.keys.len()),
                        l.keys.iter().map(|k| Sel::LightKey(id.clone(), k.uid)),
                    ),
                    selected,
                    LIGHT_H,
                )
                .on_click(cx.listener(move |this, _, window, cx| {
                    this.focus_root(window, cx);
                    this.select(track_sel.clone(), cx)
                }))
                .child(self.add_button(
                    ("add-light-key", i),
                    "Light key here (position from the game)",
                    cx.listener(move |this, _, window, cx| {
                        this.add_light_key(add_id.clone(), window, cx)
                    }),
                ));
            rows.push(
                self.row(
                    p,
                    ("row-light", i),
                    format!("light-{i}"),
                    l.keys
                        .iter()
                        .map(|k| Sel::LightKey(l.id.clone(), k.uid))
                        .collect(),
                    header,
                    LIGHT_H,
                    &majors,
                    items,
                    cx,
                ),
            );
        }

        // Events.
        {
            let items = self
                .scene
                .events
                .iter()
                .flat_map(|e| {
                    let s = Sel::Event(e.uid);
                    let span = e.span();
                    let tail = span
                        .filter(|v| *v > 0.)
                        .map(|v| self.span_tail(e.time, v, p.blue, CUE_H));
                    let chip = self
                        .chip(
                            p,
                            ("ev", e.uid),
                            e.time,
                            p.blue,
                            e.chip_label(),
                            s.clone(),
                            CUE_H,
                            cx,
                        )
                        .when(span.is_some(), |d| {
                            d.on_scroll(
                                cx.listener(move |this, ev, _, cx| this.wheel_length(&s, ev, cx)),
                            )
                        });
                    tail.into_iter().chain([chip.into_any_element()])
                })
                .collect();
            let header = self
                .track_header(
                    p,
                    "hdr-events",
                    Lucide::Zap,
                    "Game events",
                    self.issue_subtitle(
                        p,
                        format!("{} events", self.scene.events.len()),
                        self.scene.events.iter().map(|e| Sel::Event(e.uid)),
                    ),
                    false,
                    CUE_H,
                )
                .child(self.add_button(
                    "add-event",
                    "Add a game event at the playhead",
                    cx.listener(|this, _, _, cx| this.add_event(cx)),
                ));
            rows.push(
                self.row(
                    p,
                    "row-events",
                    "events".into(),
                    self.scene
                        .events
                        .iter()
                        .map(|e| Sel::Event(e.uid))
                        .collect(),
                    header,
                    CUE_H,
                    &majors,
                    items,
                    cx,
                ),
            );
        }

        // Audio.
        {
            let items = self
                .scene
                .audio
                .iter()
                .map(|a| self.audio_bar(p, a, cx))
                .collect();
            let header = self
                .track_header(
                    p,
                    "hdr-audio",
                    Lucide::Volume2,
                    "Audio",
                    self.issue_subtitle(
                        p,
                        format!("{} cues", self.scene.audio.len()),
                        self.scene.audio.iter().map(|a| Sel::Audio(a.uid)),
                    ),
                    false,
                    AUDIO_H,
                )
                .child(self.add_button(
                    "add-audio",
                    "Add an audio cue at the playhead",
                    cx.listener(|this, _, _, cx| this.add_audio(cx)),
                ));
            rows.push(self.row(
                p,
                "row-audio",
                "audio".into(),
                self.scene.audio.iter().map(|a| Sel::Audio(a.uid)).collect(),
                header,
                AUDIO_H,
                &majors,
                items,
                cx,
            ));
        }

        // Room lights.
        {
            let items = self
                .scene
                .room_lights
                .iter()
                .map(|r| {
                    let label = format!(
                        "{} {}",
                        if r.room.is_empty() { "Room" } else { &r.room },
                        if r.lights_on { "on" } else { "off" }
                    );
                    self.chip(
                        p,
                        ("rl", r.uid),
                        r.time,
                        if r.lights_on { p.green } else { p.red },
                        label,
                        Sel::RoomLight(r.uid),
                        CUE_H,
                        cx,
                    )
                    .into_any_element()
                })
                .collect();
            let header = self
                .track_header(
                    p,
                    "hdr-rooms",
                    Lucide::Lamp,
                    "Room lights",
                    format!("{} cues", self.scene.room_lights.len()),
                    false,
                    CUE_H,
                )
                .child(self.add_button(
                    "add-room",
                    "Switch room lights at the playhead",
                    cx.listener(|this, _, _, cx| this.add_room_light(cx)),
                ));
            rows.push(
                self.row(
                    p,
                    "row-rooms",
                    "rooms".into(),
                    self.scene
                        .room_lights
                        .iter()
                        .map(|r| Sel::RoomLight(r.uid))
                        .collect(),
                    header,
                    CUE_H,
                    &majors,
                    items,
                    cx,
                ),
            );
        }

        // Add-track row.
        rows.push(
            h_flex()
                .h(px(40.))
                .px_3()
                .gap_2()
                .items_center()
                .child(disable(
                    button("add-actor")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::Plus)
                        .label("Actor")
                        .tooltip("Add an actor standing on the floor you aim at in game")
                        .on_click(cx.listener(|this, _, window, cx| this.add_actor(window, cx))),
                    !self.online,
                ))
                .child(disable(
                    button("add-light")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::Plus)
                        .label("Light")
                        .tooltip("Add a light at the viewer's position")
                        .on_click(cx.listener(|this, _, window, cx| this.add_light(window, cx))),
                    !self.online,
                ))
                .into_any_element(),
        );

        let playhead_x = HEADER_W + self.time_x(self.time);
        let tracks_origin = self.tracks_origin.clone();
        let box_rect = if let Some(Drag::Box { x0, y0, x, y }) = self.drag {
            let (ox, oy) = self.tracks_origin.get();
            Some((
                x0.min(x) - ox,
                y0.min(y) - oy,
                (x - x0).abs(),
                (y - y0).abs(),
            ))
        } else {
            None
        };
        v_flex().flex_1().min_h_0().child(ruler_row).child(
            div()
                .relative()
                .flex_1()
                .min_h_0()
                .child(
                    canvas(
                        move |bounds, _, _| {
                            tracks_origin.set((bounds.origin.x.as_f32(), bounds.origin.y.as_f32()))
                        },
                        |_, _, _, _| {},
                    )
                    .absolute()
                    .size_full(),
                )
                .child(
                    div().id("tracks").size_full().overflow_y_scroll().child(
                        v_flex()
                            .on_scroll(cx.listener(Self::on_wheel))
                            .children(rows),
                    ),
                )
                .when_some(box_rect, |d, (x, y, w, h)| {
                    d.child(
                        div()
                            .absolute()
                            .left(px(x))
                            .top(px(y))
                            .w(px(w))
                            .h(px(h))
                            .border_1()
                            .border_color(p.blue)
                            .bg(p.surface_2.opacity(0.35)),
                    )
                })
                .when(playhead_x >= HEADER_W, |d| {
                    d.child(
                        div()
                            .absolute()
                            .top_0()
                            .bottom_0()
                            .left(px(playhead_x))
                            .w(px(1.))
                            .bg(p.fg),
                    )
                }),
        )
    }

    /// An audio cue as long as it really plays, with its waveform, loop seams and fade-in.
    fn audio_bar(&self, p: &Palette, a: &AudioCue, cx: &mut Context<Self>) -> AnyElement {
        let s = Sel::Audio(a.uid);
        let selected = self.selected(&s);
        let (_, end) = self.audio_end(a);
        let zoom = self.prefs.zoom;
        let x0 = self.time_x(a.time);
        let w = ((end - a.time) * zoom).max(28.);
        let h = AUDIO_H - 10.;
        let name = if a.clip_path.is_empty() {
            "Pick a clip".to_string()
        } else {
            short_path(&a.clip_path)
        };

        let mut bar = div()
            .id(("aud", a.uid))
            .absolute()
            .left(px(x0))
            .top(px(5.))
            .h(px(h))
            .w(px(w))
            .rounded(px(5.))
            .border_1()
            .border_color(self.issue_color(p, &s).unwrap_or(if selected {
                p.blue
            } else {
                p.border_strong
            }))
            .bg(p.surface_2)
            .cursor_pointer()
            .overflow_hidden();

        // Waveform: only the part on screen, one 2 px column every 3 px.
        if let Some(Wave::Ready(wave)) = self.waves.get(&a.clip_path) {
            let (_, lane_w) = self.lanes.get();
            let (from, to) = ((-x0).max(0.), (lane_w - x0).min(w));
            let pps = wave.points_per_second.max(1) as f32;
            let mut bx = (from / 3.).floor() * 3.;
            while bx < to {
                let mut t = bx / zoom;
                if a.looping && wave.duration > 0. {
                    t %= wave.duration;
                }
                let i0 = (t * pps) as usize;
                let i1 = (((t + 3. / zoom) * pps) as usize).max(i0 + 1);
                let peak = wave
                    .peaks
                    .get(i0..i1.min(wave.peaks.len()))
                    .and_then(|r| r.iter().max().copied())
                    .unwrap_or(0);
                let ph = (f32::from(peak) / 255. * (h - 6.)).max(1.);
                bar = bar.child(
                    div()
                        .absolute()
                        .left(px(bx))
                        .top(px((h - ph) / 2.))
                        .w(px(2.))
                        .h(px(ph))
                        .bg(p.faint.opacity(0.7)),
                );
                bx += 3.;
            }
            // Where a looping clip starts over.
            if a.looping && wave.duration > 0. {
                let mut seam = wave.duration;
                while seam * zoom < to {
                    if seam * zoom > from {
                        bar = bar.child(
                            div()
                                .absolute()
                                .left(px(seam * zoom))
                                .top_0()
                                .bottom_0()
                                .w(px(1.))
                                .bg(p.border_strong),
                        );
                    }
                    seam += wave.duration;
                }
            }
        }
        if a.fade_in > 0.05 {
            bar = bar.child(
                div()
                    .absolute()
                    .left_0()
                    .top_0()
                    .bottom_0()
                    .w(px((a.fade_in * zoom).min(w)))
                    .bg(p.bg.opacity(0.35)),
            );
        }
        bar.child(
            h_flex()
                .absolute()
                .left(px(4.))
                .top(px(3.))
                .max_w(px((w - 8.).max(0.)))
                .gap_1()
                .items_center()
                .px_1()
                .rounded(px(4.))
                .bg(p.surface_2.opacity(0.85))
                .child(dot(p.green).size(px(6.)))
                .when(a.is_spatial, |d| {
                    d.child(
                        div()
                            .text_size(px(10.5))
                            .font_family(FONT_MONO)
                            .text_color(p.muted)
                            .child("3D"),
                    )
                })
                .child(
                    div()
                        .min_w_0()
                        .text_size(px(11.))
                        .font_family(FONT_MONO)
                        .text_color(p.fg_2)
                        .truncate()
                        .child(name),
                )
                .when(a.looping, |d| {
                    d.child(div().text_size(px(11.)).text_color(p.muted).child("↻"))
                }),
        )
        .on_scroll(cx.listener({
            let s = s.clone();
            move |this, ev, _, cx| this.wheel_length(&s, ev, cx)
        }))
        .on_mouse_down(
            MouseButton::Left,
            cx.listener({
                let s = s.clone();
                move |this, ev, window, cx| this.begin_item(s.clone(), ev, window, cx)
            }),
        )
        .on_mouse_down(
            MouseButton::Right,
            cx.listener(move |this, ev, window, cx| this.open_item_menu(s.clone(), ev, window, cx)),
        )
        .into_any_element()
    }

    #[allow(clippy::too_many_arguments)]
    fn row(
        &self,
        p: &Palette,
        id: impl Into<ElementId>,
        row_key: String,
        row_items: Vec<Sel>,
        header: Stateful<Div>,
        h: f32,
        majors: &[f32],
        items: Vec<AnyElement>,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let end_x = self.time_x(self.scene.duration);
        let row_bounds = self.box_rows.clone();
        h_flex()
            .h(px(h))
            .flex_shrink_0()
            .border_b_1()
            .border_color(p.border)
            .child(header)
            .child(
                div()
                    .id(id)
                    .relative()
                    .flex_1()
                    .h_full()
                    .overflow_hidden()
                    .child(
                        canvas(
                            move |bounds, _, _| {
                                row_bounds.borrow_mut().insert(
                                    row_key.clone(),
                                    (
                                        bounds.origin.y.as_f32(),
                                        (bounds.origin.y + bounds.size.height).as_f32(),
                                        row_items.clone(),
                                    ),
                                );
                            },
                            |_, _, _, _| {},
                        )
                        .absolute()
                        .size_full(),
                    )
                    .children(majors.iter().map(|t| {
                        div()
                            .absolute()
                            .left(px(self.time_x(*t)))
                            .top_0()
                            .bottom_0()
                            .w(px(1.))
                            .bg(p.border)
                    }))
                    .child(
                        div()
                            .absolute()
                            .left(px(end_x))
                            .top_0()
                            .bottom_0()
                            .right(px(-4000.))
                            .bg(p.surface_2),
                    )
                    .children(items)
                    .on_mouse_down(MouseButton::Left, cx.listener(Self::begin_lane))
                    .on_mouse_down(MouseButton::Middle, cx.listener(Self::begin_pan))
                    .on_mouse_down(MouseButton::Right, cx.listener(Self::open_lane_menu)),
            )
            .into_any_element()
    }

    #[allow(clippy::too_many_arguments)]
    fn issue_subtitle(&self, p: &Palette, sub: String, items: impl Iterator<Item = Sel>) -> String {
        let n = items.filter(|s| self.issue_color(p, s).is_some()).count();
        if n == 0 {
            sub
        } else {
            format!("{sub} · ⚠ {n}")
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn track_header(
        &self,
        p: &Palette,
        id: impl Into<ElementId>,
        ico: Lucide,
        name: &str,
        sub: String,
        selected: bool,
        h: f32,
    ) -> Stateful<Div> {
        let hover = p.hover;
        h_flex()
            .id(id)
            .tooltip(|window, cx| {
                gpui_kit::component::tooltip::Tooltip::new(
                    "⚠ count: items in skipped, approximate, substitute, or anchor rooms",
                )
                .build(window, cx)
            })
            .w(px(HEADER_W))
            .h(px(h))
            .flex_shrink_0()
            .pl_3()
            .pr_1()
            .gap_2()
            .items_center()
            .border_r_1()
            .border_color(p.border)
            .when(selected, |d| d.bg(p.selected))
            .when(!selected, move |d| {
                d.bg(p.sidebar).hover(move |s| s.bg(hover))
            })
            .child(icon_sm(ico, if selected { p.fg } else { p.muted }))
            .child(
                v_flex()
                    .flex_1()
                    .min_w_0()
                    .child(
                        div()
                            .text_size(px(12.5))
                            .line_height(px(16.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(p.fg)
                            .truncate()
                            .child(name.to_string()),
                    )
                    .child(
                        div()
                            .text_size(px(11.))
                            .line_height(px(14.))
                            .text_color(p.faint)
                            .truncate()
                            .child(sub),
                    ),
            )
    }

    fn add_button(
        &self,
        id: impl Into<ElementId>,
        tip: &'static str,
        on: impl Fn(&ClickEvent, &mut Window, &mut App) + 'static,
    ) -> gpui_kit::component::button::Button {
        button(id)
            .ghost()
            .xsmall()
            .icon(Lucide::Plus)
            .tooltip(tip)
            .on_click(on)
    }

    /// Segments then markers for a transform track (camera or actor pose keys).
    fn transform_items(
        &self,
        p: &Palette,
        keys: &[TransformKey],
        cy: f32,
        make: impl Fn(u64) -> Sel,
        cx: &mut Context<Self>,
    ) -> Vec<AnyElement> {
        let mut out = Vec::new();
        for (i, seg) in segments(keys).into_iter().enumerate() {
            let (xa, xb) = (self.time_x(keys[i].time), self.time_x(keys[i + 1].time));
            out.push(segment(p, xa, xb, cy, seg));
        }
        for (k, dx) in keys.iter().zip(stack_offsets(keys.iter().map(|k| k.time))) {
            let s = make(k.uid);
            let selected = self.selected(&s);
            out.push(self.marker(
                p,
                ("key", k.uid),
                self.time_x(k.time) + dx,
                cy,
                k.blend,
                selected,
                None,
                s,
                cx,
            ));
        }
        out
    }

    fn light_items(
        &self,
        p: &Palette,
        track: &str,
        keys: &[LightKey],
        cx: &mut Context<Self>,
    ) -> Vec<AnyElement> {
        let cy = LIGHT_H / 2.;
        let mut out = Vec::new();
        for w in keys.windows(2) {
            let seg = if w[1].blend == Blend::Cut {
                Segment::Still
            } else {
                Segment::Move(w[1].blend)
            };
            out.push(segment(
                p,
                self.time_x(w[0].time),
                self.time_x(w[1].time),
                cy,
                seg,
            ));
        }
        for (k, dx) in keys.iter().zip(stack_offsets(keys.iter().map(|k| k.time))) {
            let s = Sel::LightKey(track.to_string(), k.uid);
            let selected = self.selected(&s);
            let color = crate::model::parse_hex(&k.color).map(|c| Hsla::from(rgb(c)));
            out.push(self.marker(
                p,
                ("lkey", k.uid),
                self.time_x(k.time) + dx,
                cy,
                k.blend,
                selected,
                color,
                s,
                cx,
            ));
        }
        out
    }

    #[allow(clippy::too_many_arguments)]
    fn marker(
        &self,
        p: &Palette,
        id: impl Into<ElementId>,
        x: f32,
        cy: f32,
        blend: Blend,
        selected: bool,
        color: Option<Hsla>,
        sel: Sel,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let issue = self.issue_color(p, &sel);
        let fill = color.unwrap_or(if selected { p.fg } else { p.muted });
        let (w, h, r) = match blend {
            Blend::Smooth => (11., 11., 6.),
            Blend::Linear => (10., 10., 2.),
            Blend::Cut => (4., 18., 1.),
            Blend::EaseIn | Blend::EaseOut | Blend::Spline => (11., 11., 4.),
        };
        let (w, h) = if selected { (w + 2., h + 2.) } else { (w, h) };
        let hover = p.fg_2;
        div()
            .id(id)
            .absolute()
            .left(px(x - 8.))
            .top(px(cy - 11.))
            .w(px(16.))
            .h(px(22.))
            .flex()
            .items_center()
            .justify_center()
            .cursor_pointer()
            .child(
                div()
                    .w(px(w))
                    .h(px(h))
                    .rounded(px(r))
                    .bg(fill)
                    .border_1()
                    .border_color(issue.unwrap_or(if selected { p.blue } else { p.bg }))
                    .when(!selected && color.is_none(), move |d| {
                        d.hover(move |s| s.bg(hover))
                    }),
            )
            .on_mouse_down(
                MouseButton::Left,
                cx.listener({
                    let sel = sel.clone();
                    move |this, ev, window, cx| {
                        this.begin_item(sel.clone(), ev, window, cx)
                    }
                }),
            )
            .on_mouse_down(
                MouseButton::Right,
                cx.listener(move |this, ev, window, cx| {
                    this.open_item_menu(sel.clone(), ev, window, cx)
                }),
            )
            .into_any_element()
    }

    #[allow(clippy::too_many_arguments)]
    fn chip(
        &self,
        p: &Palette,
        id: impl Into<ElementId>,
        t: f32,
        color: Hsla,
        label: String,
        sel: Sel,
        lane_h: f32,
        cx: &mut Context<Self>,
    ) -> Stateful<Div> {
        let selected = self.selected(&sel);
        h_flex()
            .id(id)
            .absolute()
            .left(px(self.time_x(t)))
            .top(px((lane_h - 20.) / 2.))
            .h(px(20.))
            .max_w(px(180.))
            .px_1p5()
            .gap_1()
            .items_center()
            .rounded(px(5.))
            .border_1()
            .border_color(self.issue_color(p, &sel).unwrap_or(if selected {
                p.blue
            } else {
                p.border_strong
            }))
            .bg(p.surface_2)
            .cursor_pointer()
            .child(dot(color).size(px(6.)))
            .child(
                div()
                    .text_size(px(11.5))
                    .text_color(p.fg_2)
                    .truncate()
                    .child(label),
            )
            .on_mouse_down(
                MouseButton::Left,
                cx.listener({
                    let sel = sel.clone();
                    move |this, ev, window, cx| {
                        this.begin_item(sel.clone(), ev, window, cx)
                    }
                }),
            )
            .on_mouse_down(
                MouseButton::Right,
                cx.listener(move |this, ev, window, cx| {
                    this.open_item_menu(sel.clone(), ev, window, cx)
                }),
            )
    }

    /// A thin bar under a chip showing how long the event lasts, with a tick at its end.
    fn span_tail(&self, t: f32, span: f32, color: Hsla, lane_h: f32) -> AnyElement {
        div()
            .absolute()
            .left(px(self.time_x(t)))
            .w(px((span * self.prefs.zoom).max(2.)))
            .top(px(lane_h - 8.))
            .h(px(3.))
            .rounded(px(2.))
            .bg(color.opacity(0.45))
            .child(
                div()
                    .absolute()
                    .right_0()
                    .top(px(-3.))
                    .w(px(2.))
                    .h(px(9.))
                    .rounded(px(1.))
                    .bg(color),
            )
            .into_any_element()
    }

    pub fn render_splitter(&self, p: &Palette, cx: &mut Context<Self>) -> impl IntoElement + use<> {
        let strong = p.border_strong;
        div()
            .id("split")
            .h(px(6.))
            .w_full()
            .flex_shrink_0()
            .cursor_row_resize()
            .bg(p.sidebar)
            .hover(move |s| s.bg(strong))
            .on_mouse_down(
                MouseButton::Left,
                cx.listener(|this, ev: &MouseDownEvent, _, cx| {
                    this.drag = Some(Drag::Split {
                        start_y: ev.position.y.as_f32(),
                        start_h: this.prefs.timeline_h,
                    });
                    cx.notify();
                }),
            )
    }
}

/// The accent on the header of the track K / C / H act on.
fn armed_bar(p: &Palette) -> Div {
    div()
        .absolute()
        .left_0()
        .top_0()
        .bottom_0()
        .w(px(3.))
        .bg(p.blue)
}

/// Markers of keys at the same time (an arrival, then a cut) fan out to the right so each one
/// can be seen and clicked.
fn stack_offsets(times: impl Iterator<Item = f32>) -> Vec<f32> {
    let mut prev = f32::NAN;
    let mut dx = 0.;
    times
        .map(|t| {
            dx = if (t - prev).abs() < 5e-4 { dx + 9. } else { 0. };
            prev = t;
            dx
        })
        .collect()
}

fn segment(p: &Palette, xa: f32, xb: f32, cy: f32, seg: Segment) -> AnyElement {
    let w = (xb - xa).max(0.);
    match seg {
        Segment::Still => div()
            .absolute()
            .left(px(xa))
            .w(px(w))
            .top(px(cy - 4.))
            .h(px(8.))
            .rounded(px(3.))
            .bg(p.selected)
            .border_1()
            .border_color(p.border_strong)
            .into_any_element(),
        Segment::Move(_) => div()
            .absolute()
            .left(px(xa))
            .w(px(w))
            .top(px(cy - 1.))
            .h(px(2.))
            .bg(p.faint)
            .into_any_element(),
    }
}
