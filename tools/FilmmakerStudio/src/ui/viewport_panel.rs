//! The game viewport: the SCP:SL client's window, captured live above the timeline.

use std::sync::Arc;

use gpui_kit::base::Selectable as _;
use gpui_kit::component::{Sizable as _, button::ButtonVariants as _, h_flex, v_flex};
use gpui_kit::prelude::*;
use gpui_kit::*;
use meow_ui::prelude::*;

use super::StudioView;
use crate::model::fmt_time;
use crate::viewport::{self, Source, is_scpsl};

impl StudioView {
    /// Moves the newest captured frame into a GPU image (called ~30×/s).
    pub fn pump_frame(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if !self.prefs.viewport {
            return;
        }
        let (w, _) = self.vp_size.get();
        self.viewport
            .set_max_width((w * window.scale_factor()).round() as u32);
        let Some(frame) = self.viewport.take(&mut self.frame_seen) else {
            // Keep the status line fresh while no frames arrive.
            if self.frame.is_none() || self.viewport.health().window.is_none() {
                cx.notify();
            }
            return;
        };
        let (fw, fh, sw, sh) = (
            frame.width,
            frame.height,
            frame.source_width,
            frame.source_height,
        );
        let Some(buf) = image::RgbaImage::from_raw(fw, fh, frame.bgra) else {
            return;
        };
        let img = Arc::new(RenderImage::new([image::Frame::new(buf)]));
        if let Some(old) = self.frame.replace(img) {
            let _ = window.drop_image(old);
        }
        self.frame_size = (sw, sh);
        cx.notify();
    }

    pub fn toggle_viewport(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.prefs.viewport = !self.prefs.viewport;
        self.viewport.set_active(self.prefs.viewport);
        if !self.prefs.viewport
            && let Some(old) = self.frame.take()
        {
            let _ = window.drop_image(old);
        }
        self.save_prefs();
        cx.notify();
    }

    fn open_source_picker(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        if self.windows.is_some() {
            self.windows = None;
            cx.notify();
            return;
        }
        let task = cx
            .background_executor()
            .spawn(async { viewport::list_windows() });
        cx.spawn_in(window, async move |this, cx| {
            let r = task.await;
            let _ = this.update_in(cx, |this, window, cx| {
                match r {
                    Ok(mut list) => {
                        list.sort_by_key(|w| (!is_scpsl(w), w.title.to_lowercase()));
                        this.windows = Some(list);
                    }
                    Err(e) => this.toast(e, window, cx),
                }
                cx.notify();
            });
        })
        .detach();
    }

    pub fn focus_game(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let Some(id) = self.viewport.health().window.map(|w| w.id) else {
            self.toast("No game window to focus", window, cx);
            return;
        };
        let task = cx
            .background_executor()
            .spawn(async move { viewport::activate(id) });
        cx.spawn_in(window, async move |this, cx| {
            if let Err(e) = task.await {
                let _ = this.update_in(cx, |this, window, cx| this.toast(e, window, cx));
            }
        })
        .detach();
    }

    pub fn render_viewport(&self, p: &Palette, cx: &mut Context<Self>) -> impl IntoElement + use<> {
        let health = self.viewport.health();
        let source = self.viewport.source();
        let (status_color, status) = match (&health.window, &health.error) {
            (Some(w), _) => (
                p.green,
                format!(
                    "{} · {}×{} · {:.0} fps",
                    if w.title.is_empty() {
                        &w.class
                    } else {
                        &w.title
                    },
                    self.frame_size.0.max(w.width as u32),
                    self.frame_size.1.max(w.height as u32),
                    health.fps
                ),
            ),
            (None, Some(e)) => (p.amber, e.clone()),
            (None, None) => (p.faint, "Looking for the game…".into()),
        };
        let grid = self.prefs.grid;

        let header = h_flex()
            .h(px(36.))
            .px_3()
            .gap_2()
            .items_center()
            .flex_shrink_0()
            .border_b_1()
            .border_color(p.border)
            .bg(p.surface)
            .child(icon_sm(Lucide::MonitorPlay, p.muted))
            .child(
                div()
                    .text_size(px(13.))
                    .font_weight(FontWeight::MEDIUM)
                    .child("Viewport"),
            )
            .child(pill(p, status, status_color))
            .child(div().flex_1())
            .child(
                button("vp-source")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::AppWindow)
                    .label(match &source {
                        Source::Auto => "Auto: SCP:SL".to_string(),
                        Source::Window { title, .. } => meow_ui::fmt::clip(title, 22),
                    })
                    .tooltip("Choose the window to show")
                    .on_click(
                        cx.listener(|this, _, window, cx| this.open_source_picker(window, cx)),
                    ),
            )
            .child(
                button("vp-grid")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::Grid3x3)
                    .when(grid, |b| b.selected(true))
                    .tooltip("Rule-of-thirds guides")
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.prefs.grid = !this.prefs.grid;
                        this.save_prefs();
                        cx.notify();
                    })),
            )
            .child(
                button("vp-focus")
                    .outline()
                    .xsmall()
                    .icon(Lucide::MousePointer2)
                    .label("Fly in Game")
                    .tooltip("Switch to Fly free and bring SCP:SL to the front (G)")
                    .on_click(cx.listener(|this, _, window, cx| this.fly_in_game(window, cx))),
            )
            .child(
                button("vp-hide")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::EyeOff)
                    .tooltip("Hide viewport (restore from titlebar or Ctrl+Shift+V)")
                    .on_click(cx.listener(|this, _, window, cx| this.toggle_viewport(window, cx))),
            );

        // Image rect inside the body for the guides (object-fit: contain).
        let (cw, ch) = self.vp_size.get();
        let (fw, fh) = self.frame_size;
        let (iw, ih, ox, oy) = if fw > 0 && fh > 0 && ch > 0. {
            let fa = fw as f32 / fh as f32;
            if cw / ch > fa {
                (ch * fa, ch, (cw - ch * fa) / 2., 0.)
            } else {
                (cw, cw / fa, 0., (ch - cw / fa) / 2.)
            }
        } else {
            (cw, ch, 0., 0.)
        };

        let size_cell = self.vp_size.clone();
        let line = gpui_kit::white().opacity(0.35);
        let mut body = div()
            .id("vp-body")
            .relative()
            .flex_1()
            .min_h_0()
            .overflow_hidden()
            .bg(gpui_kit::black())
            .child(
                canvas(
                    move |bounds, _, _| {
                        size_cell.set((bounds.size.width.as_f32(), bounds.size.height.as_f32()))
                    },
                    |_, _, _, _| {},
                )
                .absolute()
                .size_full(),
            );
        match &self.frame {
            Some(img) => {
                body = body.child(img_el(img.clone()));
                if grid {
                    for i in 1..3 {
                        let f = i as f32 / 3.;
                        body = body
                            .child(
                                div()
                                    .absolute()
                                    .left(px(ox + iw * f))
                                    .top(px(oy))
                                    .h(px(ih))
                                    .w(px(1.))
                                    .bg(line),
                            )
                            .child(
                                div()
                                    .absolute()
                                    .top(px(oy + ih * f))
                                    .left(px(ox))
                                    .w(px(iw))
                                    .h(px(1.))
                                    .bg(line),
                            );
                    }
                }
                let (mode_label, mode_color) = if let Some(rec) = &self.rec {
                    (
                        if rec.rolling {
                            "● REC"
                        } else {
                            "● REC ARMED"
                        },
                        p.red,
                    )
                } else if self.prefs.cam_preview {
                    ("PREVIEW", p.green)
                } else {
                    ("FLY FREE", p.blue)
                };
                let target_label = self
                    .armed_actor()
                    .map(|a| format!("Actor: {}", a.name))
                    .unwrap_or_else(|| "Camera".to_string());
                let room_label = self
                    .status
                    .as_ref()
                    .and_then(|s| s.target.as_ref())
                    .map(|t| t.room.as_str())
                    .filter(|r| !r.is_empty() && *r != "Unknown")
                    .map(|r| format!(" · {r}"))
                    .unwrap_or_default();
                body = body
                    .child(
                        h_flex()
                            .absolute()
                            .left(px(ox + 10.))
                            .top(px(oy + 10.))
                            .px_2()
                            .py_0p5()
                            .gap_2()
                            .items_center()
                            .rounded(px(5.))
                            .bg(gpui_kit::black().opacity(0.6))
                            .child(
                                h_flex()
                                    .gap_1()
                                    .items_center()
                                    .child(dot(mode_color).size(px(6.)))
                                    .child(
                                        div()
                                            .font_family(FONT_MONO)
                                            .text_size(px(11.))
                                            .font_weight(FontWeight::SEMIBOLD)
                                            .text_color(gpui_kit::white())
                                            .child(mode_label),
                                    ),
                            )
                            .child(
                                div()
                                    .text_size(px(11.))
                                    .text_color(gpui_kit::white().opacity(0.82))
                                    .child(format!("{target_label}{room_label}")),
                            ),
                    )
                    .child(
                        div()
                            .absolute()
                            .left(px(ox + 10.))
                            .bottom(px(oy + 10.))
                            .px_2()
                            .py_0p5()
                            .rounded(px(5.))
                            .bg(gpui_kit::black().opacity(0.6))
                            .font_family(FONT_MONO)
                            .text_size(px(12.))
                            .text_color(gpui_kit::white())
                            .child(format!(
                                "{}{}",
                                fmt_time(self.time),
                                if self.playing { "  ▶" } else { "" }
                            )),
                    )
                    .when(self.prefs.remote_control && self.online, |d| {
                        d.child(
                            div()
                                .absolute()
                                .right(px(ox + 10.))
                                .bottom(px(oy + 10.))
                                .px_2()
                                .py_0p5()
                                .rounded(px(5.))
                                .bg(gpui_kit::black().opacity(0.55))
                                .font_family(FONT_MONO)
                                .text_size(px(10.5))
                                .text_color(gpui_kit::white().opacity(0.75))
                                .child("In-game: K Key · G Cut · Y Hold · ←→ Seek · V Mode · MidClick Play"),
                        )
                    });
            }
            None => {
                body = body.child(
                    v_flex()
                        .size_full()
                        .items_center()
                        .justify_center()
                        .gap_2()
                        .child(icon(Lucide::MonitorPlay, gpui_kit::white().opacity(0.5)))
                        .child(div().text_size(px(13.)).text_color(gpui_kit::white().opacity(0.8)).child("Waiting for the SCP:SL client"))
                        .child(
                            div()
                                .max_w(px(420.))
                                .text_center()
                                .text_size(px(12.))
                                .text_color(gpui_kit::white().opacity(0.5))
                                .child("Start the game (Proton runs it on XWayland) or pick another window above. A minimized game stops sending frames."),
                        ),
                );
            }
        }

        let picker = self.windows.clone().map(|list| {
            let mut panel = v_flex()
                .id("vp-picker")
                .absolute()
                .top(px(40.))
                .right(px(8.))
                .w(px(380.))
                .max_h(px(300.))
                .overflow_y_scroll()
                .p_1()
                .gap_0p5()
                .rounded(px(10.))
                .border_1()
                .border_color(p.border_strong)
                .bg(p.surface)
                .child(
                    list_row(
                        p,
                        "src-auto",
                        source == Source::Auto,
                        Some(p.green),
                        "Auto — SCP:SL client",
                        "Follows the game across restarts",
                    )
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.viewport.set_source(Source::Auto);
                        this.windows = None;
                        cx.notify();
                    })),
                );
            for w in list {
                let selected = matches!(&source, Source::Window { id, .. } if *id == w.id);
                let title = if w.title.is_empty() {
                    w.class.clone()
                } else {
                    w.title.clone()
                };
                let sub = format!("{} · {}×{}", w.class, w.width, w.height);
                let (id, t) = (w.id, title.clone());
                panel = panel.child(
                    list_row(
                        p,
                        ("src", w.id as u64),
                        selected,
                        Some(if is_scpsl(&w) { p.green } else { p.faint }),
                        title,
                        sub,
                    )
                    .on_click(cx.listener(move |this, _, _, cx| {
                        this.viewport.set_source(Source::Window {
                            id,
                            title: t.clone(),
                        });
                        this.windows = None;
                        cx.notify();
                    })),
                );
            }
            panel
        });

        v_flex()
            .relative()
            .flex_1()
            .min_h(px(140.))
            .child(header)
            .child(
                body.on_click(cx.listener(|this, ev: &ClickEvent, window, cx| {
                    if ev.click_count() >= 2 {
                        this.fly_in_game(window, cx);
                    }
                })),
            )
            .children(picker)
    }
}

fn img_el(image: Arc<RenderImage>) -> impl IntoElement {
    img(ImageSource::Render(image))
        .size_full()
        .object_fit(ObjectFit::Contain)
}
