//! The right-hand inspector: edits whatever is selected, or the scene itself.
//!
//! Inputs are gpui-component entities. They are rebuilt when the selection (or the form's
//! shape) changes and re-synced from the scene after outside edits, skipping the focused one.

use gpui_kit::component::{
    Sizable as _,
    button::ButtonVariants as _,
    h_flex,
    input::{Input, InputEvent, InputState, Textarea, TextareaState},
    searchable_list::SearchableVec,
    select::{Select, SelectEvent, SelectState},
    v_flex,
};
use gpui_kit::prelude::*;
use gpui_kit::*;
use meow_ui::prelude::*;

use super::{Confirm, StudioView, wheel_scale};
use crate::model::{
    Blend, DOOR_ACTIONS, EVENT_TYPES, Euler, Extra, STAGE_EVENT_TYPES, Scene, Vec3, WARHEAD_ACTIONS, describe_extra, fmt_num, fmt_time,
    parse_hex,
};
use crate::selection::Sel;
use meow_ui::widgets::field_label;

const WORLD: &str = "World (absolute)";
const LIGHT_PRESETS: [(&str, &str); 6] = [
    ("#ffffff", "White"),
    ("#ffd6a0", "Warm"),
    ("#ff3b30", "Red"),
    ("#ffb020", "Amber"),
    ("#4da3ff", "Blue"),
    ("#34c759", "Green"),
];
const TINT_PRESETS: [(&str, &str); 4] = [
    ("", "None"),
    ("#ff2222", "Alarm red"),
    ("#ffb020", "Amber"),
    ("#4d8bff", "Blue"),
];

/// A text field bound to one value of the selection.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum F {
    SceneName,
    SceneDuration,
    Shake,
    TimeAmount,
    Server,
    Time,
    PosX,
    PosY,
    PosZ,
    Pitch,
    Yaw,
    Roll,
    ActorName,
    Items,
    LightName,
    Color,
    Intensity,
    Range,
    StopAt,
    Volume,
    FadeIn,
    MinDist,
    MaxDist,
    Label,
    Text,
    Subtitle,
    Target,
    EvDuration,
    Path,
    Tint,
    ActionFilter,
}

/// A searchable list bound to one value.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum P {
    Anchor,
    LookAt,
    Gait,
    SceneFallback,
    RefFallback(usize),
    RefSubstitute(usize),
    RefTie(usize),
    Role,
    EventKind,
    DoorTarget,
    FlickerTarget,
    Clip,
    Room,
}

enum FieldInput {
    Line(Entity<InputState>),
    Area(Entity<TextareaState>),
}

type PickState = Entity<SelectState<SearchableVec<SharedString>>>;

#[derive(Default)]
pub struct Inspector {
    key: Option<(Sel, String, u64)>,
    stale: bool,
    inputs: Vec<(F, FieldInput)>,
    picks: Vec<(P, PickState)>,
    view: Option<WeakEntity<StudioView>>,
    _subs: Vec<Subscription>,
}

impl Inspector {
    pub fn mark_stale(&mut self) {
        self.stale = true;
    }
}

fn num(text: &str) -> Option<f32> {
    text.trim()
        .replace(',', ".")
        .parse::<f32>()
        .ok()
        .filter(|v| v.is_finite())
}

fn pos_ref<'a>(s: &'a Scene, sel: &Sel) -> Option<&'a Vec3> {
    match sel {
        Sel::CameraKey(u) => s
            .camera_keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| &k.position),
        Sel::ActorKey(a, u) => s
            .actor(a)?
            .keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| &k.position),
        Sel::LightKey(l, u) => s
            .light(l)?
            .keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| &k.position),
        Sel::Event(u) => s.events.iter().find(|k| k.uid == *u).map(|k| &k.position),
        Sel::Audio(u) => s.audio.iter().find(|k| k.uid == *u).map(|k| &k.position),
        _ => None,
    }
}

fn pos_mut<'a>(s: &'a mut Scene, sel: &Sel) -> Option<&'a mut Vec3> {
    match sel {
        Sel::CameraKey(u) => s
            .camera_keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.position),
        Sel::ActorKey(a, u) => s
            .actor_mut(a)?
            .keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.position),
        Sel::LightKey(l, u) => s
            .light_mut(l)?
            .keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.position),
        Sel::Event(u) => s
            .events
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.position),
        Sel::Audio(u) => s
            .audio
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.position),
        _ => None,
    }
}

fn rot_ref<'a>(s: &'a Scene, sel: &Sel) -> Option<&'a Euler> {
    match sel {
        Sel::CameraKey(u) => s
            .camera_keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| &k.rotation),
        Sel::ActorKey(a, u) => s
            .actor(a)?
            .keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| &k.rotation),
        Sel::Event(u) => s.events.iter().find(|k| k.uid == *u).map(|k| &k.rotation),
        _ => None,
    }
}

fn rot_mut<'a>(s: &'a mut Scene, sel: &Sel) -> Option<&'a mut Euler> {
    match sel {
        Sel::CameraKey(u) => s
            .camera_keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.rotation),
        Sel::ActorKey(a, u) => s
            .actor_mut(a)?
            .keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.rotation),
        Sel::Event(u) => s
            .events
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.rotation),
        _ => None,
    }
}

fn blend_ref(s: &Scene, sel: &Sel) -> Option<Blend> {
    match sel {
        Sel::CameraKey(u) => s.camera_keys.iter().find(|k| k.uid == *u).map(|k| k.blend),
        Sel::ActorKey(a, u) => s
            .actor(a)?
            .keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| k.blend),
        Sel::LightKey(l, u) => s
            .light(l)?
            .keys
            .iter()
            .find(|k| k.uid == *u)
            .map(|k| k.blend),
        _ => None,
    }
}

fn blend_mut<'a>(s: &'a mut Scene, sel: &Sel) -> Option<&'a mut Blend> {
    match sel {
        Sel::CameraKey(u) => s
            .camera_keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.blend),
        Sel::ActorKey(a, u) => s
            .actor_mut(a)?
            .keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.blend),
        Sel::LightKey(l, u) => s
            .light_mut(l)?
            .keys
            .iter_mut()
            .find(|k| k.uid == *u)
            .map(|k| &mut k.blend),
        _ => None,
    }
}

/// Settings this app shows but does not edit; the browser Studio (`127.0.0.1:7799`) has forms for them.
fn extra_note(p: &Palette, extra: &Extra) -> Option<Div> {
    let rows = describe_extra(extra);
    (!rows.is_empty()).then(|| {
        v_flex()
            .gap_1()
            .child(eyebrow(p, "Kept as is (edit in the browser Studio)"))
            .children(rows.into_iter().map(|(key, value)| {
                h_flex()
                    .gap_2()
                    .text_size(px(11.5))
                    .font_family(FONT_MONO)
                    .child(div().w(px(96.)).flex_none().text_color(p.faint).child(key))
                    .child(div().flex_1().min_w_0().text_color(p.fg_2).child(value))
            }))
    })
}

fn blend_desc(b: Blend) -> &'static str {
    match b {
        Blend::Smooth => "Eases out of the previous key and into this one.",
        Blend::Linear => "Moves from the previous key at a constant speed.",
        Blend::Cut => "The previous shot holds still, then jumps here at this time.",
        Blend::EaseIn => "Starts slowly and arrives at full speed.",
        Blend::EaseOut => "Leaves at full speed and settles into this key.",
        Blend::Spline => "Passes through the keys on one curve, without stopping at them.",
    }
}

impl StudioView {
    /// A click handler that applies `f` as one undoable edit.
    fn edit_on_click<G: Fn(&mut Scene) -> bool + 'static>(
        cx: &mut Context<Self>,
        f: G,
    ) -> impl Fn(&ClickEvent, &mut Window, &mut App) + 'static + use<G> {
        let view = cx.weak_entity();
        move |_: &ClickEvent, _: &mut Window, cx: &mut App| {
            let _ = view.update(cx, |this, cx| this.edit(None, cx, |s| f(s)));
        }
    }

    fn event(&self, uid: u64) -> Option<&crate::model::GameEvent> {
        self.scene.events.iter().find(|e| e.uid == uid)
    }

    fn audio(&self, uid: u64) -> Option<&crate::model::AudioCue> {
        self.scene.audio.iter().find(|e| e.uid == uid)
    }

    /// The text a field shows for the current selection.
    fn field_value(&self, f: F) -> String {
        let (s, sel) = (&self.scene, &self.sel);
        let v3 = |pick: fn(&Vec3) -> f32| {
            pos_ref(s, sel)
                .map(|v| fmt_num(pick(v)))
                .unwrap_or_default()
        };
        let e3 = |pick: fn(&Euler) -> f32| {
            rot_ref(s, sel)
                .map(|v| fmt_num(pick(v)))
                .unwrap_or_default()
        };
        let light_key = || match sel {
            Sel::LightKey(l, u) => s.light(l).and_then(|l| l.keys.iter().find(|k| k.uid == *u)),
            _ => None,
        };
        let ev = || match sel {
            Sel::Event(u) => self.event(*u),
            _ => None,
        };
        let au = || match sel {
            Sel::Audio(u) => self.audio(*u),
            _ => None,
        };
        match f {
            F::SceneName => s.name.clone(),
            F::SceneDuration => fmt_num(s.duration),
            F::Shake => match sel {
                Sel::CameraKey(u) => s
                    .camera_keys
                    .iter()
                    .find(|k| k.uid == *u)
                    .map(|k| fmt_num(k.shake))
                    .unwrap_or_default(),
                _ => String::new(),
            },
            F::TimeAmount => fmt_num(self.time_amount),
            F::Server => self.prefs.server.clone(),
            F::Time => sel.time(s).map(fmt_num).unwrap_or_default(),
            F::PosX => v3(|v| v.x),
            F::PosY => v3(|v| v.y),
            F::PosZ => v3(|v| v.z),
            F::Pitch => e3(|v| v.pitch),
            F::Yaw => e3(|v| v.yaw),
            F::Roll => e3(|v| v.roll),
            F::ActorName => sel
                .track_id()
                .and_then(|a| s.actor(a))
                .map(|a| a.name.clone())
                .unwrap_or_default(),
            F::Items => sel
                .track_id()
                .and_then(|a| s.actor(a))
                .map(|a| a.items.join(", "))
                .unwrap_or_default(),
            F::LightName => sel
                .track_id()
                .and_then(|l| s.light(l))
                .map(|l| l.name.clone())
                .unwrap_or_default(),
            F::Color => light_key().map(|k| k.color.clone()).unwrap_or_default(),
            F::Intensity => light_key()
                .map(|k| fmt_num(k.intensity))
                .unwrap_or_default(),
            F::Range => light_key().map(|k| fmt_num(k.range)).unwrap_or_default(),
            F::StopAt => au()
                .and_then(|a| a.stop_at)
                .map(fmt_num)
                .unwrap_or_default(),
            F::Volume => au().map(|a| fmt_num(a.volume)).unwrap_or_default(),
            F::FadeIn => au().map(|a| fmt_num(a.fade_in)).unwrap_or_default(),
            F::MinDist => au().map(|a| fmt_num(a.min_distance)).unwrap_or_default(),
            F::MaxDist => au().map(|a| fmt_num(a.max_distance)).unwrap_or_default(),
            F::Label => match sel {
                Sel::Marker(u) => s
                    .markers
                    .iter()
                    .find(|m| m.uid == *u)
                    .map(|m| m.label.clone()),
                _ => ev().map(|e| e.label.clone()),
            }
            .unwrap_or_default(),
            F::Text => ev().map(|e| e.text.clone()).unwrap_or_default(),
            F::Subtitle => ev().map(|e| e.subtitle.clone()).unwrap_or_default(),
            F::Target => ev().map(|e| e.target.clone()).unwrap_or_default(),
            F::EvDuration => ev().map(|e| fmt_num(e.duration)).unwrap_or_default(),
            F::Path => match sel {
                Sel::ActorAction(a, u) => s
                    .actor(a)
                    .and_then(|a| a.actions.iter().find(|k| k.uid == *u))
                    .map(|k| k.path.clone()),
                _ => None,
            }
            .unwrap_or_default(),
            F::Tint => match sel {
                Sel::RoomLight(u) => s
                    .room_lights
                    .iter()
                    .find(|k| k.uid == *u)
                    .map(|k| k.color.clone()),
                _ => None,
            }
            .unwrap_or_default(),
            F::ActionFilter => String::new(),
        }
    }

    /// Writes a field's text into the scene (ignores unparsable numbers while typing).
    fn apply_field(&mut self, f: F, text: String, cx: &mut Context<Self>) {
        let sel = self.sel.clone();
        let tag = format!("{f:?}:{sel:?}");
        let n = num(&text);
        match f {
            F::TimeAmount => {
                if let Some(v) = n {
                    self.time_amount = v.max(0.);
                    self.confirm = None;
                    cx.notify();
                }
                return;
            }
            F::Server | F::ActionFilter => {
                cx.notify();
                return;
            }
            F::SceneName => {
                let name = text.trim().to_string();
                if !name.is_empty() {
                    self.edit(Some(&tag), cx, |s| {
                        s.name = name;
                        true
                    });
                }
                return;
            }
            F::Label if matches!(sel, Sel::Marker(_)) => {
                if let Sel::Marker(u) = sel {
                    self.edit(Some(&tag), cx, |s| {
                        s.markers
                            .iter_mut()
                            .find(|m| m.uid == u)
                            .map(|m| m.label = text)
                            .is_some()
                    });
                }
                return;
            }
            F::Label | F::Text | F::Subtitle | F::Target => {
                let Sel::Event(u) = sel else { return };
                self.edit(Some(&tag), cx, |s| {
                    let Some(e) = s.events.iter_mut().find(|e| e.uid == u) else {
                        return false;
                    };
                    match f {
                        F::Label => e.label = text,
                        F::Text => e.text = text,
                        F::Subtitle => e.subtitle = text,
                        _ => e.target = text.trim().to_string(),
                    }
                    true
                });
                return;
            }
            F::ActorName | F::Items => {
                let Some(id) = sel.track_id().map(str::to_string) else {
                    return;
                };
                self.edit(Some(&tag), cx, |s| {
                    let Some(a) = s.actor_mut(&id) else {
                        return false;
                    };
                    if f == F::ActorName {
                        a.name = text;
                    } else {
                        a.items = text
                            .split([',', ' '])
                            .map(str::trim)
                            .filter(|x| !x.is_empty())
                            .map(str::to_string)
                            .collect();
                    }
                    true
                });
                return;
            }
            F::LightName => {
                let Some(id) = sel.track_id().map(str::to_string) else {
                    return;
                };
                self.edit(Some(&tag), cx, |s| {
                    s.light_mut(&id).map(|l| l.name = text).is_some()
                });
                return;
            }
            F::Path => {
                let Sel::ActorAction(a, u) = sel else { return };
                self.edit(Some(&tag), cx, |s| {
                    s.actor_mut(&a)
                        .and_then(|a| a.actions.iter_mut().find(|k| k.uid == u))
                        .map(|k| k.path = text.trim().to_string())
                        .is_some()
                });
                return;
            }
            F::Color | F::Tint => {
                let t = text.trim().to_string();
                if !t.is_empty() && parse_hex(&t).is_none() {
                    return;
                }
                self.edit(Some(&tag), cx, |s| match &sel {
                    Sel::LightKey(l, u) if !t.is_empty() => s
                        .light_mut(l)
                        .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
                        .map(|k| k.color = t)
                        .is_some(),
                    Sel::RoomLight(u) => s
                        .room_lights
                        .iter_mut()
                        .find(|k| k.uid == *u)
                        .map(|k| k.color = t)
                        .is_some(),
                    _ => false,
                });
                return;
            }
            F::StopAt => {
                let Sel::Audio(u) = sel else { return };
                let stop = if text.trim().is_empty() {
                    None
                } else if let Some(v) = n {
                    Some(v.max(0.))
                } else {
                    return;
                };
                self.edit(Some(&tag), cx, |s| {
                    s.audio
                        .iter_mut()
                        .find(|a| a.uid == u)
                        .map(|a| a.stop_at = stop)
                        .is_some()
                });
                return;
            }
            _ => {}
        }

        let Some(v) = n else { return };
        self.edit(Some(&tag), cx, |s| match f {
            F::SceneDuration => {
                s.duration = v.max(1.);
                true
            }
            F::Time => sel.set_time(s, v),
            F::Shake => match &sel {
                Sel::CameraKey(u) => s
                    .camera_keys
                    .iter_mut()
                    .find(|k| k.uid == *u)
                    .map(|k| k.shake = v.clamp(0., 1.))
                    .is_some(),
                _ => false,
            },
            F::PosX | F::PosY | F::PosZ => pos_mut(s, &sel)
                .map(|p| match f {
                    F::PosX => p.x = v,
                    F::PosY => p.y = v,
                    _ => p.z = v,
                })
                .is_some(),
            F::Pitch | F::Yaw | F::Roll => rot_mut(s, &sel)
                .map(|r| match f {
                    F::Pitch => r.pitch = v,
                    F::Yaw => r.yaw = v,
                    _ => r.roll = v,
                })
                .is_some(),
            F::Intensity | F::Range => match &sel {
                Sel::LightKey(l, u) => s
                    .light_mut(l)
                    .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
                    .map(|k| {
                        if f == F::Intensity {
                            k.intensity = v.max(0.)
                        } else {
                            k.range = v.max(0.1)
                        }
                    })
                    .is_some(),
                _ => false,
            },
            F::Volume | F::FadeIn | F::MinDist | F::MaxDist => match &sel {
                Sel::Audio(u) => s
                    .audio
                    .iter_mut()
                    .find(|a| a.uid == *u)
                    .map(|a| match f {
                        F::Volume => a.volume = v.clamp(0., 5.),
                        F::FadeIn => a.fade_in = v.max(0.),
                        F::MinDist => a.min_distance = v.max(0.),
                        _ => a.max_distance = v.max(0.5),
                    })
                    .is_some(),
                _ => false,
            },
            F::EvDuration => match &sel {
                Sel::Event(u) => s
                    .events
                    .iter_mut()
                    .find(|e| e.uid == *u)
                    .map(|e| e.duration = v.max(0.))
                    .is_some(),
                _ => false,
            },
            _ => false,
        });
    }

    fn pick_items(&self, pk: P) -> (Vec<SharedString>, String, bool) {
        let c = &self.catalog;
        let with = |mut list: Vec<String>, first: Option<&str>, cur: &str| {
            if let Some(f) = first {
                list.insert(0, f.to_string());
            }
            if !cur.is_empty() && !list.iter().any(|x| x == cur) {
                list.insert(usize::from(first.is_some()), cur.to_string());
            }
            list.into_iter().map(SharedString::from).collect::<Vec<_>>()
        };
        let ev = match &self.sel {
            Sel::Event(u) => self.event(*u).cloned(),
            _ => None,
        };
        match pk {
            P::LookAt => {
                let id = match &self.sel {
                    Sel::CameraKey(u) => self
                        .scene
                        .camera_keys
                        .iter()
                        .find(|k| k.uid == *u)
                        .map(|k| k.look_at.as_str())
                        .unwrap_or(""),
                    _ => "",
                };
                let labels: Vec<String> = self
                    .scene
                    .actors
                    .iter()
                    .map(|a| format!("{} ({})", a.name, a.id))
                    .collect();
                let cur = self
                    .scene
                    .actors
                    .iter()
                    .find(|a| a.id == id)
                    .map(|a| format!("{} ({})", a.name, a.id))
                    .unwrap_or_else(|| {
                        if id.is_empty() {
                            "None".into()
                        } else {
                            format!("Missing ({id})")
                        }
                    });
                (with(labels, Some("None"), &cur), cur, true)
            }
            P::Gait => {
                let cur = self
                    .sel
                    .track_id()
                    .and_then(|id| self.scene.actor(id))
                    .map(|a| a.gait.clone())
                    .unwrap_or_else(|| "auto".into());
                (
                    with(
                        vec![
                            "auto".into(),
                            "walk".into(),
                            "sprint".into(),
                            "sneak".into(),
                        ],
                        None,
                        &cur,
                    ),
                    cur,
                    false,
                )
            }
            P::SceneFallback => {
                let cur = self.scene.room_fallback.clone();
                (
                    with(vec!["skip".into(), "anchor".into()], None, &cur),
                    cur,
                    false,
                )
            }
            P::RefFallback(i) | P::RefSubstitute(i) | P::RefTie(i) => {
                let r = &self.scene.room_refs[i];
                match pk {
                    P::RefFallback(_) => {
                        let cur = r.fallback.clone();
                        (
                            with(
                                vec![
                                    "inherit".into(),
                                    "skip".into(),
                                    "anchor".into(),
                                    "substitute".into(),
                                ],
                                None,
                                &cur,
                            ),
                            cur,
                            false,
                        )
                    }
                    P::RefSubstitute(_) => {
                        // Adds to the list (tried in order); the listed ones are shown as chips.
                        let listed = substitute_list(&r.substitute);
                        let rooms = c.rooms.iter().filter(|t| !listed.contains(t)).cloned().collect();
                        (with(rooms, None, ""), String::new(), true)
                    }
                    _ => {
                        let cur = r.on_tie.clone();
                        (
                            with(vec!["nearest".into(), "fallback".into()], None, &cur),
                            cur,
                            false,
                        )
                    }
                }
            }
            P::Anchor => {
                let cur = if self.scene.anchor_room.is_empty() {
                    WORLD.to_string()
                } else {
                    self.scene.anchor_room.clone()
                };
                (with(c.rooms.clone(), Some(WORLD), &cur), cur, true)
            }
            P::Role => {
                let cur = self
                    .sel
                    .track_id()
                    .and_then(|a| self.scene.actor(a))
                    .map(|a| a.role.clone())
                    .unwrap_or_default();
                (with(c.roles.clone(), None, &cur), cur, true)
            }
            P::EventKind => {
                let cur = ev.map(|e| e.kind).unwrap_or_default();
                (
                    EVENT_TYPES.iter().chain(&STAGE_EVENT_TYPES).map(|s| SharedString::from(*s)).collect(),
                    cur,
                    false,
                )
            }
            P::DoorTarget => {
                let cur = ev
                    .map(|e| {
                        if e.target.is_empty() {
                            "All".into()
                        } else {
                            e.target
                        }
                    })
                    .unwrap_or_default();
                (with(c.doors.clone(), Some("All"), &cur), cur, true)
            }
            P::FlickerTarget => {
                let cur = ev
                    .map(|e| {
                        if e.target.is_empty() {
                            "All".into()
                        } else {
                            e.target
                        }
                    })
                    .unwrap_or_default();
                (with(c.rooms.clone(), Some("All"), &cur), cur, true)
            }
            P::Clip => {
                let cur = match &self.sel {
                    Sel::Audio(u) => self
                        .audio(*u)
                        .map(|a| a.clip_path.clone())
                        .unwrap_or_default(),
                    _ => String::new(),
                };
                (with(c.audio_files.clone(), None, &cur), cur, true)
            }
            P::Room => {
                let cur = match &self.sel {
                    Sel::RoomLight(u) => self
                        .scene
                        .room_lights
                        .iter()
                        .find(|r| r.uid == *u)
                        .map(|r| r.room.clone())
                        .unwrap_or_default(),
                    _ => String::new(),
                };
                (with(c.rooms.clone(), None, &cur), cur, true)
            }
        }
    }

    fn apply_pick(&mut self, pk: P, value: String, cx: &mut Context<Self>) {
        let sel = self.sel.clone();
        let tag = format!("{pk:?}:{sel:?}");
        let actor_id = if pk == P::LookAt {
            self.scene
                .actors
                .iter()
                .find(|a| format!("{} ({})", a.name, a.id) == value)
                .map(|a| a.id.clone())
                .unwrap_or_default()
        } else {
            String::new()
        };
        self.edit(Some(&tag), cx, |s| match pk {
            P::LookAt => match &sel {
                Sel::CameraKey(u) => s
                    .camera_keys
                    .iter_mut()
                    .find(|k| k.uid == *u)
                    .map(|k| k.look_at = actor_id)
                    .is_some(),
                _ => false,
            },
            P::Gait => sel
                .track_id()
                .and_then(|id| s.actor_mut(id))
                .map(|a| a.gait = value)
                .is_some(),
            P::SceneFallback => {
                s.room_fallback = value;
                true
            }
            P::RefFallback(i) | P::RefSubstitute(i) | P::RefTie(i) => s
                .room_refs
                .get_mut(i)
                .map(|r| match pk {
                    P::RefFallback(_) => r.fallback = value,
                    P::RefSubstitute(_) => {
                        let mut list = substitute_list(&r.substitute);
                        if !list.contains(&value) {
                            list.push(value);
                        }
                        r.substitute = list.join(", ");
                    }
                    _ => r.on_tie = value,
                })
                .is_some(),
            P::Anchor => {
                s.anchor_room = if value == WORLD { String::new() } else { value };
                true
            }
            P::Role => sel
                .track_id()
                .and_then(|a| s.actor_mut(a).map(|a| a.role = value))
                .is_some(),
            P::EventKind | P::DoorTarget | P::FlickerTarget => match &sel {
                Sel::Event(u) => s
                    .events
                    .iter_mut()
                    .find(|e| e.uid == *u)
                    .map(|e| {
                        if pk == P::EventKind {
                            e.apply_kind_defaults(&value)
                        } else {
                            e.target = value
                        }
                    })
                    .is_some(),
                _ => false,
            },
            P::Clip => match &sel {
                Sel::Audio(u) => s
                    .audio
                    .iter_mut()
                    .find(|a| a.uid == *u)
                    .map(|a| a.clip_path = value)
                    .is_some(),
                _ => false,
            },
            P::Room => match &sel {
                Sel::RoomLight(u) => s
                    .room_lights
                    .iter_mut()
                    .find(|r| r.uid == *u)
                    .map(|r| r.room = value)
                    .is_some(),
                _ => false,
            },
        });
    }

    /// The fields (text inputs, multi-line flag, placeholder) and lists the selection needs.
    fn form_shape(&self) -> (Vec<(F, bool, &'static str)>, Vec<P>) {
        use F::*;
        let xyz = [(PosX, false, "0"), (PosY, false, "0"), (PosZ, false, "0")];
        let pyr = [(Pitch, false, "0"), (Yaw, false, "0"), (Roll, false, "0")];
        let t = (Time, false, "0");
        match &self.sel {
            Sel::None => {
                (
                    vec![
                        (SceneName, false, "SceneName"),
                        (SceneDuration, false, "15"),
                        (TimeAmount, false, "1"),
                        (Server, false, crate::api::DEFAULT_SERVER),
                    ],
                    std::iter::once(P::Anchor)
                        .chain(std::iter::once(P::SceneFallback))
                        .chain(self.scene.room_refs.iter().enumerate().flat_map(|(i, _)| {
                            [P::RefFallback(i), P::RefSubstitute(i), P::RefTie(i)]
                        }))
                        .collect(),
                )
            }
            Sel::CameraKey(_) => (
                [t].into_iter()
                    .chain(xyz)
                    .chain(pyr)
                    .chain([(Shake, false, "0")])
                    .collect(),
                vec![P::LookAt],
            ),
            Sel::ActorKey(..) => ([t].into_iter().chain(xyz).chain(pyr).collect(), vec![]),
            Sel::Actor(_) => (
                vec![
                    (ActorName, false, "Actor"),
                    (Items, false, "GunE11SR, KeycardMTFOperative"),
                    (ActionFilter, false, "Filter actions…"),
                ],
                vec![P::Role, P::Gait],
            ),
            Sel::ActorAction(..) => (vec![t, (Path, false, "Category/Action")], vec![]),
            Sel::Light(_) => (vec![(LightName, false, "Key Light")], vec![]),
            Sel::LightKey(..) => (
                [t].into_iter()
                    .chain(xyz)
                    .chain([
                        (Color, false, "#ffffff"),
                        (Intensity, false, "300"),
                        (Range, false, "12"),
                    ])
                    .collect(),
                vec![],
            ),
            Sel::Event(u) => {
                let kind = self.event(*u).map(|e| e.kind.clone()).unwrap_or_default();
                let mut f = vec![t, (Label, false, "Timeline label (optional)")];
                let mut p = vec![P::EventKind];
                match kind.as_str() {
                    "Cassie" => f.extend([
                        (Text, true, "pitch_0.9 .G3 facility lockdown"),
                        (Subtitle, true, "Subtitle (optional)"),
                    ]),
                    "Hint" | "Broadcast" => f.extend([
                        (EvDuration, false, "5"),
                        (Text, true, "<size=28>Text</size>"),
                    ]),
                    "Door" => {
                        f.push((EvDuration, false, "30"));
                        p.push(P::DoorTarget);
                    }
                    "Explosion" => f.extend(xyz),
                    "FlickerLights" => {
                        f.push((EvDuration, false, "4"));
                        p.push(P::FlickerTarget);
                    }
                    "Schematic" => {
                        f.extend([
                            (Target, false, "EzFacilityManager"),
                            (EvDuration, false, "0"),
                        ]);
                        f.extend(xyz);
                        f.extend(pyr);
                    }
                    "CustomCue" => f.extend([
                        (Target, false, "Phase2Start"),
                        (Text, true, "Payload (optional)"),
                    ]),
                    kind if STAGE_EVENT_TYPES.contains(&kind) => {
                        f.extend([
                            (Text, true, "Title text"),
                            (Target, false, "#ffffff"),
                            (EvDuration, false, "0.5"),
                        ]);
                        f.extend(xyz);
                    }
                    _ => {}
                }
                (f, p)
            }
            Sel::Audio(u) => {
                let spatial = self.audio(*u).is_some_and(|a| a.is_spatial);
                let mut f = vec![
                    t,
                    (StopAt, false, "End"),
                    (Volume, false, "1"),
                    (FadeIn, false, "0"),
                ];
                if spatial {
                    f.extend([(MinDist, false, "1"), (MaxDist, false, "35")]);
                    f.extend(xyz);
                }
                (f, vec![P::Clip])
            }
            Sel::RoomLight(_) => (vec![t, (Tint, false, "#ff2222")], vec![P::Room]),
            Sel::Marker(_) => (vec![t, (Label, false, "Marker")], vec![]),
        }
    }

    fn form_key(&self) -> (Sel, String, u64) {
        let variant = match &self.sel {
            Sel::Event(u) => self.event(*u).map(|e| e.kind.clone()).unwrap_or_default(),
            Sel::Audio(u) => self
                .audio(*u)
                .map(|a| a.is_spatial.to_string())
                .unwrap_or_default(),
            Sel::None => format!(
                "{:?}",
                self.scene
                    .room_refs
                    .iter()
                    .map(|r| (&r.id, &r.fallback))
                    .collect::<Vec<_>>()
            ),
            Sel::CameraKey(_) => format!(
                "{:?}",
                self.scene
                    .actors
                    .iter()
                    .map(|a| (&a.id, &a.name))
                    .collect::<Vec<_>>()
            ),
            _ => String::new(),
        };
        (self.sel.clone(), variant, self.catalog_gen)
    }

    /// Rebuilds the form when the selection changed, else re-syncs values after outside edits.
    pub fn ensure_inspector(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        let key = self.form_key();
        if self.insp.key.as_ref() != Some(&key) {
            self.rebuild_inspector(key, window, cx);
        } else if self.insp.stale {
            self.sync_inspector(window, cx);
        }
    }

    fn rebuild_inspector(
        &mut self,
        key: (Sel, String, u64),
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        let (fields, picks) = self.form_shape();
        let mut subs = Vec::new();
        let mut inputs = Vec::new();
        for (f, area, ph) in fields {
            let value = self.field_value(f);
            if area {
                let st = cx.new(|cx| {
                    TextareaState::new(window, cx)
                        .auto_grow(2, 8)
                        .placeholder(ph)
                        .default_value(value)
                });
                subs.push(cx.subscribe_in(
                    &st,
                    window,
                    move |this, st, ev: &InputEvent, window, cx| {
                        this.on_input(f, st.read(cx).value().to_string(), ev, window, cx)
                    },
                ));
                inputs.push((f, FieldInput::Area(st)));
            } else {
                let st = cx.new(|cx| {
                    InputState::new(window, cx)
                        .placeholder(ph)
                        .default_value(value)
                });
                subs.push(cx.subscribe_in(
                    &st,
                    window,
                    move |this, st, ev: &InputEvent, window, cx| {
                        this.on_input(f, st.read(cx).value().to_string(), ev, window, cx)
                    },
                ));
                inputs.push((f, FieldInput::Line(st)));
            }
        }
        let mut pick_states = Vec::new();
        for pk in picks {
            let (items, current, searchable) = self.pick_items(pk);
            let cur = SharedString::from(current);
            let st = cx.new(|cx| {
                let mut s = SelectState::new(SearchableVec::new(items), None, window, cx)
                    .searchable(searchable);
                s.set_selected_value(&cur, window, cx);
                s
            });
            subs.push(cx.subscribe_in(
                &st,
                window,
                move |this, _, ev: &SelectEvent<SearchableVec<SharedString>>, window, cx| {
                    let SelectEvent::Confirm(Some(v)) = ev else {
                        return;
                    };
                    this.apply_pick(pk, v.to_string(), cx);
                    this.focus_root(window, cx);
                },
            ));
            pick_states.push((pk, st));
        }
        self.insp = Inspector {
            key: Some(key),
            stale: false,
            inputs,
            picks: pick_states,
            view: Some(cx.weak_entity()),
            _subs: subs,
        };
    }

    fn on_input(
        &mut self,
        f: F,
        value: String,
        ev: &InputEvent,
        window: &mut Window,
        cx: &mut Context<Self>,
    ) {
        match ev {
            InputEvent::Change => self.apply_field(f, value, cx),
            InputEvent::PressEnter {
                secondary: false,
                shift: false,
            } => {
                if f == F::Server {
                    self.set_server(value, window, cx);
                }
                if !matches!(f, F::Text | F::Subtitle) {
                    self.focus_root(window, cx);
                }
            }
            InputEvent::Blur => {
                self.insp.mark_stale();
                cx.notify();
            }
            _ => {}
        }
    }

    fn sync_inspector(&mut self, window: &mut Window, cx: &mut Context<Self>) {
        self.insp.stale = false;
        let wanted: Vec<(usize, String)> = self
            .insp
            .inputs
            .iter()
            .enumerate()
            .filter(|(_, (f, _))| !matches!(f, F::ActionFilter | F::Server))
            .map(|(i, (f, _))| (i, self.field_value(*f)))
            .collect();
        for (i, value) in wanted {
            match &self.insp.inputs[i].1 {
                FieldInput::Line(st) => {
                    let st = st.clone();
                    if st.read(cx).focus_handle(cx).is_focused(window)
                        || st.read(cx).value() == value.as_str()
                    {
                        continue;
                    }
                    st.update(cx, |s, cx| s.set_value(value, window, cx));
                }
                FieldInput::Area(st) => {
                    let st = st.clone();
                    if st.read(cx).focus_handle(cx).is_focused(window)
                        || st.read(cx).value() == value.as_str()
                    {
                        continue;
                    }
                    st.update(cx, |s, cx| s.set_value(value, window, cx));
                }
            }
        }
        let picks: Vec<(PickState, SharedString)> = self
            .insp
            .picks
            .iter()
            .map(|(pk, st)| (st.clone(), SharedString::from(self.pick_items(*pk).1)))
            .collect();
        for (st, cur) in picks {
            if st.read(cx).selected_value() != Some(&cur) {
                st.update(cx, |s, cx| s.set_selected_value(&cur, window, cx));
            }
        }
    }

    /// The amount one wheel step changes a number field by, if the wheel adjusts it.
    fn wheel_step(&self, f: F) -> Option<f32> {
        Some(match f {
            F::Time | F::StopAt | F::FadeIn | F::EvDuration => self.snap_step(),
            F::SceneDuration | F::Pitch | F::Yaw | F::Roll => 1.,
            F::PosX | F::PosY | F::PosZ => 0.1,
            F::Range | F::MinDist | F::MaxDist => 0.5,
            F::Intensity => 10.,
            F::Volume | F::Shake => 0.05,
            _ => return None,
        })
    }

    /// The wheel over a number field: up raises it, Shift ×10, Ctrl or Alt ×0.1. Times also
    /// move the playhead, like the ‹ › buttons. An empty "Stop at" starts from where it ends.
    fn wheel_field(&mut self, f: F, ev: &ScrollEvent, window: &mut Window, cx: &mut Context<Self>) {
        let Some(step) = self.wheel_step(f) else {
            return;
        };
        let Some(steps) = self.wheel_steps(ev) else {
            return;
        };
        cx.stop_propagation();
        if steps == 0. {
            return;
        }
        let d = steps * step * wheel_scale(&ev.modifiers);
        if f == F::Time {
            self.nudge_selected(d, cx);
        } else {
            let current = match (f, &self.sel) {
                (F::StopAt, Sel::Audio(u)) => self.audio(*u).map(|a| self.audio_end(a).1),
                _ => num(&self.field_value(f)),
            };
            let Some(v) = current else { return };
            self.apply_field(f, fmt_num(((v + d) * 1000.).round() / 1000.), cx);
        }
        // The field may have focus, which the regular re-sync skips.
        let value = self.field_value(f);
        if let Some((_, FieldInput::Line(st))) = self.insp.inputs.iter().find(|(g, _)| *g == f)
            && st.read(cx).value() != value.as_str()
        {
            st.clone()
                .update(cx, |s, cx| s.set_value(value, window, cx));
        }
    }

    // ── rendering ──────────────────────────────────────────────────────────────────────────

    fn inp(&self, f: F) -> AnyElement {
        match self
            .insp
            .inputs
            .iter()
            .find(|(g, _)| *g == f)
            .map(|(_, i)| i)
        {
            Some(FieldInput::Line(st)) => {
                let mono = !matches!(
                    f,
                    F::SceneName | F::ActorName | F::LightName | F::Label | F::ActionFilter
                );
                let wheel = self.wheel_step(f).and(self.insp.view.clone());
                div()
                    .w_full()
                    .when(mono, |d| d.font_family(FONT_MONO))
                    .when_some(wheel, |d, view| {
                        d.on_scroll(move |ev, window, cx| {
                            let _ = view.update(cx, |this, cx| this.wheel_field(f, ev, window, cx));
                        })
                    })
                    .child(Input::new(st).small())
                    .into_any_element()
            }
            Some(FieldInput::Area(st)) => Textarea::new(st).into_any_element(),
            None => div().into_any_element(),
        }
    }

    fn pick(&self, pk: P) -> AnyElement {
        match self.insp.picks.iter().find(|(g, _)| *g == pk) {
            Some((_, st)) => Select::new(st)
                .small()
                .menu_max_h(px(340.))
                .into_any_element(),
            None => div().into_any_element(),
        }
    }

    fn fld(&self, p: &Palette, label: &str, f: F) -> Div {
        field(p, label, None, self.inp(f)).flex_1().min_w_0()
    }

    /// The time field with steppers: ‹ › move by the grid step (Shift-free fine tuning is the
    /// field itself), the crosshair moves the item to the playhead.
    fn time_field(&self, p: &Palette, label: &str, cx: &mut Context<Self>) -> Div {
        let step = self.snap_step();
        let nudge = move |d: f32| {
            move |this: &mut Self, _: &ClickEvent, _: &mut Window, cx: &mut Context<Self>| {
                this.nudge_selected(d, cx)
            }
        };
        v_flex()
            .flex_1()
            .min_w_0()
            .gap_1p5()
            .child(field_label(p, label, None))
            .child(
                h_flex()
                    .gap_1()
                    .items_center()
                    .child(div().flex_1().min_w_0().child(self.inp(F::Time)))
                    .child(
                        button("t-dec")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::ChevronLeft)
                            .tooltip(format!("−{} s (Alt+←)", fmt_num(step)))
                            .on_click(cx.listener(nudge(-step))),
                    )
                    .child(
                        button("t-inc")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::ChevronRight)
                            .tooltip(format!("+{} s (Alt+→)", fmt_num(step)))
                            .on_click(cx.listener(nudge(step))),
                    )
                    .child(
                        button("t-here")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::Locate)
                            .tooltip(format!("Move to the playhead, {} (M)", fmt_time(self.time)))
                            .on_click(
                                cx.listener(|this, _, _, cx| this.move_selected_to_playhead(cx)),
                            ),
                    ),
            )
    }

    /// Which room a position is stored relative to, and whether that survives a new map seed.
    fn room_note(&self, p: &Palette) -> Option<Div> {
        let s = &self.scene;
        let (room, reference) = self.selection_room(&self.sel)?;
        let (color, title, desc) = if !reference.is_empty() {
            let r = s.room_refs.iter().find(|r| r.id == reference);
            let title = r
                .map(|r| {
                    format!(
                        "{} · {}",
                        r.kind,
                        if r.is_type_only() {
                            "by type".to_string()
                        } else {
                            r.landmarks
                                .first()
                                .map(|l| format!("near {} ({} hops)", l.kind, l.hops))
                                .unwrap_or_else(|| r.zone.clone())
                        }
                    )
                })
                .unwrap_or_else(|| format!("Unknown room reference: {reference}"));
            let status = self.ref_status(reference);
            let desc = match status {
                Some("skipped") => "Not in this map — skipped".into(),
                Some("approximate") => "⚠ approximate".into(),
                Some("substitute") => "⚠ substitute".into(),
                Some("anchor") => "⚠ anchor".into(),
                Some(v) => v.to_string(),
                None => "Not checked".into(),
            };
            (self.ref_color(p, reference).unwrap_or(p.muted), title, desc)
        } else if !room.is_empty() {
            (
                p.amber,
                format!(
                    "Legacy: uses the first {room} in the map — convert in Scene › Rooms to set its fallback, or P to pin this instance"
                ),
                String::new(),
            )
        } else if !s.anchor_room.is_empty() {
            (
                p.amber,
                format!("Relative to the anchor room {}", s.anchor_room),
                "Captured in a room that exists more than once.".to_string(),
            )
        } else {
            (p.amber, "World coordinates".to_string(), "Fine on Surface; inside the facility it moves with the map seed. Capture again to pin it to a room.".to_string())
        };
        Some(
            h_flex()
                .gap_2()
                .items_start()
                .child(dot(color).mt(px(5.)))
                .child(
                    v_flex()
                        .min_w_0()
                        .child(
                            div()
                                .text_size(px(12.5))
                                .text_color(p.fg_2)
                                .child(sel("room-title", title)),
                        )
                        .child(
                            div()
                                .text_size(px(11.5))
                                .text_color(p.faint)
                                .child(sel("room-desc", desc)),
                        ),
                ),
        )
    }

    fn triple(&self, p: &Palette, label: &str, fs: [(&str, F); 3]) -> Div {
        v_flex()
            .gap_1p5()
            .child(eyebrow(p, label))
            .child(h_flex().gap_2().children(fs.map(|(l, f)| {
                h_flex()
                    .flex_1()
                    .min_w_0()
                    .gap_1p5()
                    .items_center()
                    .child(
                        div()
                            .w(px(12.))
                            .text_size(px(11.))
                            .font_family(FONT_MONO)
                            .text_color(p.faint)
                            .child(l.to_string()),
                    )
                    .child(div().flex_1().min_w_0().child(self.inp(f)))
            })))
    }

    fn blend_picker(&self, p: &Palette, cx: &mut Context<Self>) -> Option<Div> {
        let current = blend_ref(&self.scene, &self.sel)?;
        Some(
            v_flex()
                .gap_1p5()
                .child(eyebrow(p, "Transition into this key"))
                .child(h_flex().flex_wrap().gap_1p5().children(Blend::ALL.map(|b| {
                    let sel = self.sel.clone();
                    choice(
                        p,
                        SharedString::from(format!("blend-{}", b.label())),
                        b.label(),
                        b == current,
                    )
                    .on_click(cx.listener(move |this, _, _, cx| {
                        this.edit(None, cx, |s| blend_mut(s, &sel).map(|x| *x = b).is_some());
                    }))
                })))
                .child(
                    div()
                        .text_size(px(12.))
                        .text_color(p.muted)
                        .child(sel("blend-desc", blend_desc(current))),
                ),
        )
    }

    /// Re-place the selected item from the game (P) and go look at it.
    fn capture_buttons(&self, cx: &mut Context<Self>) -> Div {
        let online = self.online;
        let actor_key = matches!(self.sel, Sel::ActorKey(..));
        h_flex()
            .gap_2()
            .flex_wrap()
            .child(disable(
                button("cap-into")
                    .outline()
                    .small()
                    .icon(Lucide::Crosshair)
                    .label(if actor_key {
                        "Place where I aim"
                    } else {
                        "Place where I am"
                    })
                    .tooltip(if actor_key {
                        "Move this key onto the floor you look at in game (P)"
                    } else {
                        "Move this to your position and view in game (P)"
                    })
                    .on_click(cx.listener(|this, _, window, cx| this.place_selected(window, cx))),
                !online,
            ))
            .when(actor_key, |d| {
                d.child(disable(
                    button("face-me")
                        .ghost()
                        .small()
                        .icon(Lucide::ScanFace)
                        .label("Face me")
                        .tooltip("Turn toward where you are in game")
                        .on_click(cx.listener(|this, _, window, cx| this.face_viewer(window, cx))),
                    !online,
                ))
            })
            .child(disable(
                button("tp-here")
                    .ghost()
                    .small()
                    .icon(Lucide::Navigation)
                    .label("Go & Fly")
                    .tooltip("Teleport viewer here in Fly free mode and focus SCP:SL (Shift+G)")
                    .on_click(cx.listener(|this, _, window, cx| {
                        this.teleport_and_fly(this.sel.clone(), true, window, cx)
                    })),
                !online,
            ))
    }

    #[allow(clippy::too_many_arguments)]
    fn switch_row(
        &self,
        p: &Palette,
        id: &'static str,
        label: &str,
        desc: &str,
        on: bool,
        cx: &mut Context<Self>,
        set: fn(&mut Scene, &Sel, bool) -> bool,
    ) -> Div {
        h_flex()
            .gap_3()
            .items_center()
            .child(
                v_flex()
                    .flex_1()
                    .min_w_0()
                    .child(
                        div()
                            .text_size(px(12.5))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(p.fg_2)
                            .child(label.to_string()),
                    )
                    .when(!desc.is_empty(), |d| {
                        d.child(
                            div()
                                .text_size(px(11.5))
                                .text_color(p.faint)
                                .child(desc.to_string()),
                        )
                    }),
            )
            .child(switch(id).small().checked(on).on_click(cx.listener(
                move |this, v: &bool, _, cx| {
                    let (sel, v) = (this.sel.clone(), *v);
                    this.edit(None, cx, |s| set(s, &sel, v));
                },
            )))
    }

    pub fn render_inspector(
        &mut self,
        p: &Palette,
        _window: &mut Window,
        cx: &mut Context<Self>,
    ) -> impl IntoElement + use<> {
        let sel = self.sel.clone();
        let mut header = h_flex()
            .h(px(56.))
            .px_4()
            .gap_2()
            .items_center()
            .flex_shrink_0()
            .border_b_1()
            .border_color(p.border)
            .child(
                div()
                    .text_size(px(15.))
                    .font_weight(FontWeight::SEMIBOLD)
                    .child(sel.title()),
            )
            .when_some(sel.time(&self.scene), |d, t| d.child(tag(p, fmt_time(t))));
        header = header.child(div().flex_1());
        if sel != Sel::None {
            header = header.child(
                button("dup")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::CopyPlus)
                    .tooltip(if sel.is_item() {
                        "Duplicate at the playhead (Ctrl+D)"
                    } else {
                        "Duplicate track"
                    })
                    .on_click(cx.listener(|this, _, _, cx| this.duplicate_selected(cx))),
            );
            let armed = self.confirm == Some(Confirm::DeleteSel(sel.clone()));
            header = header.child(if armed {
                button("del-confirm")
                    .danger()
                    .xsmall()
                    .icon(Lucide::Trash)
                    .label("Confirm delete")
                    .on_click(
                        cx.listener(|this, _, window, cx| this.delete_selected(true, window, cx)),
                    )
            } else {
                button("del")
                    .ghost()
                    .xsmall()
                    .icon(Lucide::Trash)
                    .tooltip("Delete (Del)")
                    .on_click(
                        cx.listener(|this, _, window, cx| this.delete_selected(true, window, cx)),
                    )
            });
        }

        let count = self.selected_items().len();
        let body = match &sel {
            Sel::None => self.render_scene_form(p, cx),
            Sel::CameraKey(_) | Sel::ActorKey(..) => self.render_transform_form(p, cx),
            Sel::Actor(id) => self.render_actor_form(p, id.clone(), cx),
            Sel::ActorAction(a, u) => self.render_action_form(p, a.clone(), *u, cx),
            Sel::Light(_) => self.render_light_form(p, cx),
            Sel::LightKey(..) => self.render_light_key_form(p, cx),
            Sel::Event(u) => self.render_event_form(p, *u, cx),
            Sel::Audio(u) => self.render_audio_form(p, *u, cx),
            Sel::RoomLight(u) => self.render_room_form(p, *u, cx),
            Sel::Marker(_) => v_flex()
                .child(self.time_field(p, "Time (s)", cx))
                .child(self.fld(p, "Label", F::Label)),
        };

        v_flex()
            .w(px(320.))
            .h_full()
            .flex_shrink_0()
            .border_l_1()
            .border_color(p.border)
            .bg(p.surface)
            .child(header)
            .child(
                div()
                    .id("insp-scroll")
                    .flex_1()
                    .min_h_0()
                    .overflow_y_scroll()
                    .on_scroll(cx.listener(|this, _: &ScrollEvent, _, _| this.note_scroll()))
                    .child(
                        v_flex()
                            .p_4()
                            .gap_4()
                            .when(count > 1, |d| {
                                d.child(
                                    v_flex()
                                        .gap_2()
                                        .child(format!("{count} items selected"))
                                        .child(
                                            button("group-delete")
                                                .outline()
                                                .small()
                                                .label(
                                                    if self.confirm
                                                        == Some(Confirm::DeleteSel(sel.clone()))
                                                    {
                                                        "Confirm delete"
                                                    } else {
                                                        "Delete"
                                                    },
                                                )
                                                .on_click(cx.listener(|this, _, window, cx| {
                                                    this.delete_selected(true, window, cx)
                                                })),
                                        )
                                        .child(
                                            button("group-duplicate")
                                                .outline()
                                                .small()
                                                .label("Duplicate at playhead")
                                                .on_click(cx.listener(|this, _, _, cx| {
                                                    this.duplicate_selected(cx)
                                                })),
                                        )
                                        .child(
                                            button("group-move")
                                                .outline()
                                                .small()
                                                .label("Move to playhead")
                                                .on_click(cx.listener(|this, _, _, cx| {
                                                    this.move_selected_to_playhead(cx)
                                                })),
                                        ),
                                )
                            })
                            .child(body.gap_4()),
                    ),
            )
    }

    fn render_scene_form(&self, p: &Palette, cx: &mut Context<Self>) -> Div {
        let online = self.online;
        let armed = self.confirm == Some(Confirm::DeleteScene);
        let is_lobby = self.lobby.as_deref() == Some(self.scene.name.as_str());
        let looping = self.scene.looping;
        let shortcuts: &[(&str, &str)] = &[
            ("G / Shift+G", "Fly in Game / Teleport to key & Fly"),
            ("V", "Toggle Preview ↔ Fly free"),
            ("Space", "Play / pause"),
            ("K / C / H", "Key / Cut / Hold (Shift+K/C auto-advances)"),
            ("P / B", "Update pose from game / Cycle transition"),
            ("R", "Record the actor's walk"),
            ("← →", "Step 0.1 s (Shift 1 s, Ctrl 0.01 s)"),
            ("[ ]", "Prev / next item (Shift: on armed track)"),
            ("T / M", "Type a time / Move selection to playhead"),
            ("Alt ← →", "Nudge selection (Ctrl: 0.01 s)"),
            ("Del", "Delete item immediately (Ctrl+Z to undo)"),
            ("Double-click", "Go to key in Fly free mode"),
            ("Right-click", "Timeline context menu"),
            ("Middle-drag", "Pan timeline horizontally"),
            ("Ctrl+Shift+V", "Toggle game viewport"),
            ("F1", "Full shortcuts & in-game remote keys"),
        ];
        v_flex()
            .child(field(p, "Name", Some("animations/<name>.scene.json"), self.inp(F::SceneName)))
            .child(h_flex().gap_1().child(button("save-template").outline().small().label("Save as template").on_click(cx.listener(|this,_,window,cx|this.save_as_template(window,cx)))).child(button("export-scene").outline().small().label("Export…").on_click(cx.listener(|this,_,window,cx|this.export_scene(window,cx)))).child(button("check-scene").ghost().small().label("Check").on_click(cx.listener(|this,_,window,cx|this.check_scene(window,cx)))))
            .when_some(Self::name_error(&self.scene.name), |d, e| d.child(div().text_size(px(12.)).text_color(p.red).child(e)))
            .when_some(self.pending_rename().filter(|_| Self::name_error(&self.scene.name).is_none()), |d, old| {
                d.child(
                    v_flex()
                        .gap_2()
                        .p_3()
                        .rounded(px(10.))
                        .border_1()
                        .border_color(p.border_strong)
                        .bg(p.surface_2)
                        .child(div().text_size(px(12.5)).text_color(p.fg_2).child(sel("rename-note", format!("Saving renames {old} → {}", self.scene.name.trim()))))
                        .child(
                            h_flex()
                                .gap_2()
                                .child(disable(
                                    button("rename-now").outline().small().icon(Lucide::Pencil).label("Rename").on_click(cx.listener(|this, _, window, cx| this.save(false, window, cx))),
                                    !online,
                                ))
                                .child(disable(
                                    button("save-copy")
                                        .ghost()
                                        .small()
                                        .icon(Lucide::CopyPlus)
                                        .label("Save as a copy")
                                        .tooltip(format!("Keep {old} and save this as a new scene"))
                                        .on_click(cx.listener(|this, _, window, cx| this.save_with(false, true, window, cx))),
                                    !online,
                                )),
                        ),
                )
            })
            .child(
                h_flex()
                    .gap_2()
                    .items_end()
                    .child(self.fld(p, "Duration (s)", F::SceneDuration))
                    .child(
                        button("fit-duration")
                            .ghost()
                            .xsmall()
                            .label("Fit")
                            .tooltip("Set duration to the latest timeline item / audio end")
                            .on_click(cx.listener(|this, _, window, cx| {
                                let last_item = this
                                    .scene
                                    .item_times()
                                    .into_iter()
                                    .fold(0.0_f32, f32::max);
                                let last_audio = this
                                    .scene
                                    .audio
                                    .iter()
                                    .filter(|a| !a.looping)
                                    .map(|a| this.audio_end(a).1)
                                    .fold(0.0_f32, f32::max);
                                let end = last_item.max(last_audio).max(1.);
                                this.edit(None, cx, |s| {
                                    s.duration = (end * 100.).ceil() / 100.;
                                    true
                                });
                                this.toast(
                                    format!("Duration fitted to {}", fmt_time(this.scene.duration)),
                                    window,
                                    cx,
                                );
                            })),
                    )
                    .child(
                        h_flex()
                            .h(px(28.))
                            .gap_2()
                            .items_center()
                            .child(switch("scene-loop").small().checked(looping).on_click(cx.listener(|this, v: &bool, _, cx| {
                                let v = *v;
                                this.edit(None, cx, |s| {
                                    s.looping = v;
                                    true
                                });
                            })))
                            .child(div().text_size(px(12.5)).text_color(p.fg_2).child("Loop")),
                    ),
            )
            .child(v_flex().gap_2().child(eyebrow(p, "Time"))
                .child(self.fld(p, "Seconds", F::TimeAmount))
                .child(button("insert-time").outline().small().label("Insert at playhead").on_click(cx.listener(|this, _, _, cx| {
                    let (at, amount) = (this.time, this.time_amount); this.confirm = None;
                    if amount > 0. { this.edit(None, cx, |s| { crate::selection::change_time(s, at, amount, false); true }); }
                })))
                .child(button("remove-time").outline().small().label(if self.confirm == Some(Confirm::RemoveTime(self.time, self.time_amount)) { "Confirm remove" } else { "Remove at playhead" }).on_click(cx.listener(|this, _, _, cx| {
                    let (at, amount) = (this.time, this.time_amount);
                    if amount <= 0. { return; }
                    let count = crate::selection::timeline_items(&this.scene).into_iter().chain(this.scene.markers.iter().map(|m| Sel::Marker(m.uid))).filter(|i| i.time(&this.scene).is_some_and(|t| t >= at && t < at + amount)).count();
                    if count > 0 && this.confirm != Some(Confirm::RemoveTime(at, amount)) { this.confirm = Some(Confirm::RemoveTime(at, amount)); cx.notify(); return; }
                    this.confirm = None; this.edit(None, cx, |s| { crate::selection::change_time(s, at, amount, true); true });
                }))))
            .child(self.render_rooms(p, cx))
            .child(
                v_flex()
                    .gap_1p5()
                    .child(field(p, "Fallback anchor room", None, self.pick(P::Anchor)))
                    .child(div().text_size(px(12.)).text_color(p.muted).child(sel(
                        "anchor-desc",
                        "Captures remember the room you stand in. This room is only used for keys captured in rooms that exist more than once, and for older scenes.",
                    ))),
            )
            .child(
                h_flex()
                    .gap_2()
                    .flex_wrap()
                    .child(disable(
                        button("set-lobby")
                            .outline()
                            .small()
                            .icon(Lucide::Clapperboard)
                            .label(if is_lobby { "Lobby animation ✓" } else { "Save as lobby animation" })
                            .tooltip("Save, then play it on the waiting screen")
                            .on_click(cx.listener(|this, _, window, cx| this.save(true, window, cx))),
                        !online,
                    ))
                    .child(disable(
                        button("scene-dup")
                            .ghost()
                            .small()
                            .icon(Lucide::CopyPlus)
                            .label("Duplicate")
                            .tooltip("Save a copy and switch to it")
                            .on_click(cx.listener(|this, _, window, cx| this.duplicate_scene(window, cx))),
                        !online,
                    ))
                    .child(if armed {
                        button("scene-del-confirm").danger().small().icon(Lucide::Trash).label("Confirm delete").on_click(cx.listener(|this, _, window, cx| this.delete_scene(window, cx)))
                    } else {
                        disable(
                            button("scene-del").ghost().small().icon(Lucide::Trash).label("Delete scene").on_click(cx.listener(|this, _, window, cx| this.delete_scene(window, cx))),
                            !online && self.saved.is_some(),
                        )
                    }),
            )
            .child(div().h(px(1.)).bg(p.border))
            .child(field(p, "Studio bridge", Some("Enter to connect"), self.inp(F::Server)))
            .child(div().h(px(1.)).bg(p.border))
            .child(
                v_flex().gap_1().child(eyebrow(p, "Shortcuts").pb_1()).children(shortcuts.iter().map(|&(k, d)| {
                    h_flex()
                        .gap_3()
                        .items_center()
                        .child(h_flex().w(px(84.)).flex_shrink_0().child(tag(p, k)))
                        .child(div().text_size(px(12.)).text_color(p.muted).child(d))
                })),
            )
    }

    fn render_rooms(&self, p: &Palette, cx: &mut Context<Self>) -> Div {
        let supported = self.status.as_ref().is_none_or(|s| s.protocol >= 3);
        let mut card = v_flex().gap_2().child(eyebrow(p, "Rooms"));
        if !supported {
            return card.child(
                div()
                    .text_color(p.amber)
                    .child("Update the plugin to use room fallbacks"),
            );
        }
        card = card.child(field(
            p,
            "Default fallback",
            None,
            self.pick(P::SceneFallback),
        ));
        let legacy = self.scene.legacy_room_count();
        if legacy > 0 {
            card = card.child(
                v_flex()
                    .gap_2()
                    .p_2()
                    .border_1()
                    .border_color(p.amber)
                    .rounded(px(6.))
                    .child(div().text_size(px(12.)).text_color(p.fg_2).child(format!(
                        "{legacy} items only name a room type (saved before room references). Convert them to set a fallback per room; nothing moves."
                    )))
                    .child(
                        button("convert-legacy-rooms")
                            .outline()
                            .small()
                            .label("Convert legacy rooms")
                            .on_click(cx.listener(|this, _, window, cx| {
                                let mut changed = 0;
                                this.edit(None, cx, |s| {
                                    changed = s.convert_legacy_rooms();
                                    changed > 0
                                });
                                this.toast(format!("{changed} items now use room references — set fallbacks below"), window, cx);
                                this.run_check(window, cx);
                            })),
                    ),
            );
        }
        if self.scene.room_refs.is_empty() {
            card = card.child(
                div()
                    .text_size(px(12.))
                    .text_color(p.faint)
                    .child("Capture keys to list the rooms they use"),
            );
        }
        for (i, r) in self.scene.room_refs.iter().enumerate() {
            let count = self.room_usage(&r.id);
            let landmark = if r.is_type_only() {
                "By type (converted) — the first one when a map has several; P on a key pins its instance".to_string()
            } else {
                r.landmarks
                    .first()
                    .map(|l| format!("near {} ({} hops)", l.kind, l.hops))
                    .unwrap_or_else(|| r.zone.clone())
            };
            let status = self.ref_status(&r.id).unwrap_or("not checked");
            let mut row = v_flex()
                .gap_1()
                .p_2()
                .border_1()
                .border_color(p.border)
                .rounded(px(6.))
                .child(
                    div()
                        .text_size(px(12.5))
                        .text_color(p.fg)
                        .child(if r.zone.is_empty() {
                            format!("{} · {} items", r.kind, count)
                        } else {
                            format!("{} · {} · {} items", r.kind, r.zone, count)
                        }),
                )
                .child(
                    div()
                        .text_size(px(11.5))
                        .text_color(p.faint)
                        .child(landmark),
                )
                .child(
                    div()
                        .text_size(px(11.5))
                        .text_color(self.ref_color(p, &r.id).unwrap_or(p.muted))
                        .child(status.to_string()),
                )
                .child(field(p, "Fallback", None, self.pick(P::RefFallback(i))));
            if r.fallback == "substitute" {
                let chips = substitute_list(&r.substitute).into_iter().enumerate().map(|(n, kind)| {
                    let remove = kind.clone();
                    button(("sub-remove", i * 100 + n))
                        .ghost()
                        .xsmall()
                        .icon(Lucide::X)
                        .label(kind)
                        .tooltip("Remove from the list")
                        .on_click(Self::edit_on_click(cx, move |s| {
                            s.room_refs.get_mut(i).is_some_and(|r| {
                                let list: Vec<String> = substitute_list(&r.substitute).into_iter().filter(|t| *t != remove).collect();
                                r.substitute = list.join(", ");
                                true
                            })
                        }))
                });
                row = row
                    .child(h_flex().gap_1().flex_wrap().children(chips))
                    .child(field(p, "Add a substitute room", Some("tried in order"), self.pick(P::RefSubstitute(i))));
            }
            row = row.child(field(p, "On tie", None, self.pick(P::RefTie(i))));
            card = card.child(row);
        }
        card = card.child(
            button("check-rooms")
                .outline()
                .small()
                .label("Check now")
                .on_click(cx.listener(|this, _, window, cx| this.check_scene(window, cx))),
        );
        if let Some(report) = &self.check {
            let issues: Vec<String> = report
                .missing_clips
                .iter()
                .map(|v| format!("Missing clip: {v}"))
                .chain(
                    report
                        .unknown_items
                        .iter()
                        .map(|v| format!("Unknown item: {v}")),
                )
                .chain(
                    report
                        .unknown_roles
                        .iter()
                        .map(|v| format!("Unknown role: {v}")),
                )
                .collect();
            if issues.is_empty() {
                card = card.child(
                    div()
                        .text_color(p.green)
                        .text_size(px(12.))
                        .child("All good"),
                );
            } else {
                for issue in issues {
                    card = card.child(div().text_color(p.amber).text_size(px(12.)).child(issue));
                }
            }
        } else {
            card = card.child(
                div()
                    .text_color(p.faint)
                    .text_size(px(12.))
                    .child("Not checked"),
            );
        }
        card
    }

    fn render_transform_form(&self, p: &Palette, cx: &mut Context<Self>) -> Div {
        let actor = match &self.sel {
            Sel::ActorKey(a, _) => self.scene.actor(a).map(|a| a.name.clone()),
            _ => None,
        };
        v_flex()
            .when_some(actor, |d, name| {
                d.child(
                    h_flex()
                        .gap_2()
                        .child(eyebrow(p, "Actor"))
                        .child(tag(p, name)),
                )
            })
            .child(self.time_field(p, "Time (s)", cx))
            .children(self.blend_picker(p, cx))
            .child(self.triple(
                p,
                "Position",
                [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
            ))
            .children(self.room_note(p))
            .child(self.triple(
                p,
                "Rotation",
                [("P", F::Pitch), ("Y", F::Yaw), ("R", F::Roll)],
            ))
            .child({
                let sel_level = self.sel.clone();
                let sel_flip = self.sel.clone();
                h_flex()
                    .gap_1p5()
                    .child(
                        button("rot-level")
                            .ghost()
                            .xsmall()
                            .label("Level (P=0, R=0)")
                            .tooltip("Zero pitch and roll for a level horizon")
                            .on_click(Self::edit_on_click(cx, move |s| {
                                rot_mut(s, &sel_level)
                                    .map(|r| {
                                        r.pitch = 0.;
                                        r.roll = 0.;
                                    })
                                    .is_some()
                            })),
                    )
                    .child(
                        button("rot-flip")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::RotateCw)
                            .label("Flip 180°")
                            .tooltip("Rotate yaw by 180°")
                            .on_click(Self::edit_on_click(cx, move |s| {
                                rot_mut(s, &sel_flip)
                                    .map(|r| {
                                        r.yaw = (r.yaw + 180.).rem_euclid(360.);
                                    })
                                    .is_some()
                            })),
                    )
            })
            .when(matches!(self.sel, Sel::CameraKey(_)), |d| d
                .child(field(p, "Look at", None, self.pick(P::LookAt)))
                .child(self.fld(p, "Shake", F::Shake))
                .child(div().text_color(p.faint).text_size(px(12.)).child(format!("FOV: {}", match &self.sel { Sel::CameraKey(u) => self.scene.camera_keys.iter().find(|k| k.uid == *u).map(|k| fmt_num(k.fov)).unwrap_or_default(), _ => String::new() })))
                .child(div().text_color(p.faint).text_size(px(11.5)).child("Stored only — the game does not let the server change a player's field of view")))
            .children(match &self.sel {
                Sel::CameraKey(u) => self
                    .scene
                    .camera_keys
                    .iter()
                    .find(|k| k.uid == *u)
                    .and_then(|k| extra_note(p, &k.extra)),
                _ => None,
            })
            .child(self.capture_buttons(cx))
    }

    fn render_actor_form(&self, p: &Palette, id: String, cx: &mut Context<Self>) -> Div {
        let Some(actor) = self.scene.actor(&id) else {
            return v_flex();
        };
        let noclip = actor.noclip;
        let keys = actor.keys.len();
        let filter = match self.insp.inputs.iter().find(|(f, _)| *f == F::ActionFilter) {
            Some((_, FieldInput::Line(st))) => st.read(cx).value().to_lowercase(),
            _ => String::new(),
        };
        let fetching = self.fetching_actions.as_deref() == Some(id.as_str());
        let list = self.actions_cache.get(&id).cloned().unwrap_or_default();
        let shown: Vec<String> = list
            .iter()
            .filter(|a| filter.is_empty() || a.to_lowercase().contains(&filter))
            .take(150)
            .cloned()
            .collect();
        let total = list.len();

        let (id_key, id_fetch) = (id.clone(), id.clone());
        let actions = card(p)
            .child(
                card_header(p, "Dummy actions")
                    .child(header_meta(
                        p,
                        if total > 0 {
                            format!("{} / {total}", shown.len())
                        } else {
                            String::new()
                        },
                    ))
                    .child(disable(
                        button("fetch-actions")
                            .ghost()
                            .xsmall()
                            .icon(Lucide::RefreshCw)
                            .label(if fetching { "Loading…" } else { "Load" })
                            .tooltip("Spawn the dummy and list what it can do")
                            .on_click(cx.listener(move |this, _, window, cx| {
                                this.fetch_actions(id_fetch.clone(), window, cx)
                            })),
                        !self.online || fetching,
                    )),
            )
            .child(
                v_flex()
                    .p_3()
                    .gap_2()
                    .child(self.inp(F::ActionFilter))
                    .child(if shown.is_empty() {
                        div()
                            .py_3()
                            .text_size(px(12.))
                            .text_color(p.muted)
                            .child(if total == 0 {
                                "Load the actions to pin reloads, shots, emotes … on the timeline."
                            } else {
                                "No action matches the filter."
                            })
                            .into_any_element()
                    } else {
                        v_flex()
                            .children(shown.into_iter().enumerate().map(|(i, path)| {
                                let (pin_id, fire_id, pin_path, fire_path) =
                                    (id.clone(), id.clone(), path.clone(), path.clone());
                                h_flex()
                                    .h(px(28.))
                                    .gap_1()
                                    .items_center()
                                    .child(
                                        div()
                                            .flex_1()
                                            .min_w_0()
                                            .text_size(px(11.5))
                                            .font_family(FONT_MONO)
                                            .text_color(p.fg_2)
                                            .truncate()
                                            .child(path),
                                    )
                                    .child(
                                        button(("act-pin", i))
                                            .ghost()
                                            .xsmall()
                                            .icon(Lucide::Plus)
                                            .tooltip("Pin at the playhead")
                                            .on_click(cx.listener(move |this, _, window, cx| {
                                                this.pin_action(
                                                    pin_id.clone(),
                                                    pin_path.clone(),
                                                    window,
                                                    cx,
                                                )
                                            })),
                                    )
                                    .child(
                                        button(("act-fire", i))
                                            .ghost()
                                            .xsmall()
                                            .icon(Lucide::Play)
                                            .tooltip("Do it now")
                                            .on_click(cx.listener(move |this, _, window, cx| {
                                                this.fire_action(
                                                    fire_id.clone(),
                                                    fire_path.clone(),
                                                    window,
                                                    cx,
                                                )
                                            })),
                                    )
                            }))
                            .into_any_element()
                    }),
            );

        let face_travel = actor.face_travel;
        let span = match (actor.keys.first(), actor.keys.last()) {
            (Some(a), Some(b)) => {
                format!("{keys} keys · {} – {}", fmt_time(a.time), fmt_time(b.time))
            }
            _ => "No keys yet".to_string(),
        };
        let online = self.online;
        let recording = self.rec.is_some();
        let here = actor
            .keys
            .iter()
            .rev()
            .find(|k| k.time <= self.time + 5e-4)
            .or(actor.keys.first())
            .map(|k| Sel::ActorKey(id.clone(), k.uid));
        let (k_id, c_id, h_id) = (id_key.clone(), id_key.clone(), id_key);
        let blocking = card(p)
            .child(card_header(p, "Blocking").child(header_meta(p, span)))
            .child(
                v_flex()
                    .p_3()
                    .gap_3()
                    .child(div().text_size(px(12.)).text_color(p.muted).child(
                        "While this actor is selected, K / C / H / R work on it. In game, look at the floor where it should stand.",
                    ))
                    .child(
                        h_flex()
                            .gap_1p5()
                            .flex_wrap()
                            .child(disable(
                                button("a-walk")
                                    .outline()
                                    .small()
                                    .icon(Lucide::Footprints)
                                    .label("Walk here")
                                    .tooltip("Walk to the floor you aim at, arriving at the playhead (K)")
                                    .on_click(cx.listener(move |this, _, window, cx| this.add_actor_key(k_id.clone(), Blend::Smooth, window, cx))),
                                !online,
                            ))
                            .child(disable(
                                button("a-jump")
                                    .outline()
                                    .small()
                                    .icon(Lucide::Scissors)
                                    .label("Jump")
                                    .tooltip("Jump to the floor you aim at, at the playhead (C)")
                                    .on_click(cx.listener(move |this, _, window, cx| this.add_actor_key(c_id.clone(), Blend::Cut, window, cx))),
                                !online,
                            ))
                            .child(disable(
                                button("a-hold")
                                    .outline()
                                    .small()
                                    .icon(Lucide::Timer)
                                    .label("Hold")
                                    .tooltip("Stand still until the playhead (H)")
                                    .on_click(cx.listener(move |this, _, window, cx| this.add_actor_hold(h_id.clone(), window, cx))),
                                keys == 0,
                            ))
                            .child(disable(
                                button("a-rec")
                                    .when(recording, |b| b.danger())
                                    .when(!recording, |b| b.outline())
                                    .small()
                                    .icon(Lucide::CircleDot)
                                    .label(if recording { "Stop" } else { "Record walk" })
                                    .tooltip("R: the scene plays from the playhead once you move in game; your walk becomes the keys (replacing those in that span)")
                                    .on_click(cx.listener(|this, _, window, cx| this.toggle_record(window, cx))),
                                !online,
                            )),
                    )
                    .when_some(here, |d, key| {
                        d.child(disable(
                            button("a-goto")
                                .ghost()
                                .small()
                                .icon(Lucide::Navigation)
                                .label("Go to the actor")
                                .tooltip("Teleport the viewer to where it stands at the playhead")
                                .on_click(cx.listener(move |this, _, window, cx| this.teleport_to(key.clone(), window, cx))),
                            !online,
                        ))
                    }),
            );

        v_flex()
            .child(self.fld(p, "Name", F::ActorName))
            .child(field(p, "Role", None, self.pick(P::Role)))
            .child(field(
                p,
                "Gait",
                Some("Sets replicated movement state; animation speed follows the path."),
                self.pick(P::Gait),
            ))
            .child(field(
                p,
                "Items",
                Some("ItemType, comma separated"),
                self.inp(F::Items),
            ))
            .children(self.items_note(p, &actor.items))
            .child(self.switch_row(
                p,
                "actor-face",
                "Face where it walks",
                "Turns along its path while moving; stands as keyed",
                face_travel,
                cx,
                |s, sel, v| {
                    sel.track_id()
                        .and_then(|a| s.actor_mut(a))
                        .map(|a| a.face_travel = v)
                        .is_some()
                },
            ))
            .child(self.switch_row(
                p,
                "actor-noclip",
                "Noclip",
                "Lets it hover or stand inside geometry",
                noclip,
                cx,
                |s, sel, v| {
                    sel.track_id()
                        .and_then(|a| s.actor_mut(a))
                        .map(|a| a.noclip = v)
                        .is_some()
                },
            ))
            .child(blocking)
            .child(actions)
    }

    /// Under an actor's Items: names the game does not know, else what it holds in its hand.
    fn items_note(&self, p: &Palette, items: &[String]) -> Option<Div> {
        let known = &self.catalog.items;
        let unknown: Vec<&str> = items
            .iter()
            .map(String::as_str)
            .filter(|n| !known.is_empty() && !known.iter().any(|k| k.eq_ignore_ascii_case(n)))
            .collect();
        let (color, text) = if !unknown.is_empty() {
            (
                p.red,
                format!("Not an item: {} — these are skipped", unknown.join(", ")),
            )
        } else {
            let held = items
                .iter()
                .find(|n| !n.to_ascii_lowercase().starts_with("armor"))?;
            (
                p.faint,
                format!("Holds {held} in hand (the first item); the rest stay in its inventory"),
            )
        };
        Some(
            div()
                .mt(px(-8.))
                .text_size(px(11.5))
                .text_color(color)
                .child(sel("items-note", text)),
        )
    }

    fn render_action_form(
        &self,
        p: &Palette,
        actor: String,
        uid: u64,
        cx: &mut Context<Self>,
    ) -> Div {
        let name = self
            .scene
            .actor(&actor)
            .map(|a| a.name.clone())
            .unwrap_or_default();
        let pin = self.scene.actor(&actor).and_then(|a| a.actions.iter().find(|k| k.uid == uid));
        let body = v_flex()
            .child(
                h_flex()
                    .gap_2()
                    .child(eyebrow(p, "Actor"))
                    .child(tag(p, name)),
            )
            .child(self.time_field(p, "Time (s)", cx));
        if let Some(pin) = pin.filter(|k| k.is_cue()) {
            return body.children(extra_note(p, &pin.extra));
        }
        body.child(field(
                p,
                "Action",
                Some("DummyActions path"),
                self.inp(F::Path),
            ))
            .child(disable(
                button("fire-now")
                    .outline()
                    .small()
                    .icon(Lucide::Play)
                    .label("Do it now")
                    .on_click(cx.listener(move |this, _, window, cx| {
                        let path = this.field_value(F::Path);
                        this.fire_action(actor.clone(), path, window, cx)
                    })),
                !self.online,
            ))
    }

    fn render_light_form(&self, p: &Palette, cx: &mut Context<Self>) -> Div {
        let Some(id) = self.sel.track_id().map(str::to_string) else {
            return v_flex();
        };
        let shadows = self.scene.light(&id).is_some_and(|l| l.shadows);
        v_flex()
            .child(self.fld(p, "Name", F::LightName))
            .child(self.switch_row(
                p,
                "light-shadows",
                "Shadows",
                "",
                shadows,
                cx,
                |s, sel, v| {
                    sel.track_id()
                        .and_then(|l| s.light_mut(l))
                        .map(|l| l.shadows = v)
                        .is_some()
                },
            ))
            .child(disable(
                button("light-key")
                    .outline()
                    .small()
                    .icon(Lucide::Plus)
                    .label("Key at playhead")
                    .tooltip("New key at the viewer's position, copying the last color")
                    .on_click(cx.listener(move |this, _, window, cx| {
                        this.add_light_key(id.clone(), window, cx)
                    })),
                !self.online,
            ))
    }

    fn render_light_key_form(&self, p: &Palette, cx: &mut Context<Self>) -> Div {
        let color = parse_hex(&self.field_value(F::Color))
            .map(|c| Hsla::from(rgb(c)))
            .unwrap_or(p.fg);
        let sel = self.sel.clone();
        let set_color = |hex: &'static str| {
            let sel = sel.clone();
            move |s: &mut Scene| match &sel {
                Sel::LightKey(l, u) => s
                    .light_mut(l)
                    .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
                    .map(|k| k.color = hex.into())
                    .is_some(),
                _ => false,
            }
        };
        let set_int = |v: f32| {
            let sel = sel.clone();
            move |s: &mut Scene| match &sel {
                Sel::LightKey(l, u) => s
                    .light_mut(l)
                    .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
                    .map(|k| k.intensity = v)
                    .is_some(),
                _ => false,
            }
        };
        v_flex()
            .child(self.time_field(p, "Time (s)", cx))
            .children(self.blend_picker(p, cx))
            .child(self.triple(
                p,
                "Position",
                [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
            ))
            .children(self.room_note(p))
            .child(self.capture_buttons(cx))
            .child(
                v_flex()
                    .gap_1p5()
                    .child(eyebrow(p, "Color"))
                    .child(
                        h_flex()
                            .gap_2()
                            .items_center()
                            .child(
                                div()
                                    .size(px(22.))
                                    .flex_shrink_0()
                                    .rounded(px(6.))
                                    .border_1()
                                    .border_color(p.border_strong)
                                    .bg(color),
                            )
                            .child(div().flex_1().child(self.inp(F::Color))),
                    )
                    .child(
                        h_flex()
                            .gap_1p5()
                            .children(LIGHT_PRESETS.map(|(hex, name)| {
                                let c = Hsla::from(rgb(parse_hex(hex).unwrap_or(0xffffff)));
                                div()
                                    .id(SharedString::from(format!("preset-{name}")))
                                    .size(px(20.))
                                    .rounded_full()
                                    .border_1()
                                    .border_color(p.border_strong)
                                    .bg(c)
                                    .cursor_pointer()
                                    .on_click(Self::edit_on_click(cx, set_color(hex)))
                            })),
                    ),
            )
            .child(
                h_flex()
                    .gap_3()
                    .child(self.fld(p, "Intensity", F::Intensity))
                    .child(self.fld(p, "Range (m)", F::Range)),
            )
            .child(
                h_flex()
                    .gap_1p5()
                    .child(
                        choice(p, "int-subtle", "Subtle 20", false)
                            .on_click(Self::edit_on_click(cx, set_int(20.))),
                    )
                    .child(
                        choice(p, "int-key", "Key 400", false)
                            .on_click(Self::edit_on_click(cx, set_int(400.))),
                    )
                    .child(
                        choice(p, "int-flash", "Flash 2000", false)
                            .on_click(Self::edit_on_click(cx, set_int(2000.))),
                    ),
            )
    }

    fn render_event_form(&self, p: &Palette, uid: u64, cx: &mut Context<Self>) -> Div {
        let Some(ev) = self.event(uid).cloned() else {
            return v_flex();
        };
        let set_action = |a: &'static str| {
            move |s: &mut Scene| {
                s.events
                    .iter_mut()
                    .find(|e| e.uid == uid)
                    .map(|e| e.action = a.into())
                    .is_some()
            }
        };
        let set_target = |t: &'static str| {
            move |s: &mut Scene| {
                s.events
                    .iter_mut()
                    .find(|e| e.uid == uid)
                    .map(|e| e.target = t.into())
                    .is_some()
            }
        };
        fn set_flag(s: &mut Scene, sel: &Sel, v: bool) -> bool {
            match sel {
                Sel::Event(u) => s
                    .events
                    .iter_mut()
                    .find(|e| e.uid == *u)
                    .map(|e| e.flag = v)
                    .is_some(),
                _ => false,
            }
        }

        let mut body = v_flex()
            .child(self.time_field(p, "Time (s)", cx))
            .child(field(p, "Type", None, self.pick(P::EventKind)))
            .child(self.fld(p, "Label", F::Label));
        body = match ev.kind.as_str() {
            "Cassie" => body
                .child(field(
                    p,
                    "Announcement",
                    Some("CASSIE words"),
                    self.inp(F::Text),
                ))
                .child(field(p, "Subtitle", None, self.inp(F::Subtitle)))
                .child(self.switch_row(
                    p,
                    "ev-flag",
                    "Clear the queue",
                    "Drop announcements still waiting",
                    ev.flag,
                    cx,
                    set_flag,
                )),
            "Hint" | "Broadcast" => body
                .child(
                    v_flex().gap_1p5().child(eyebrow(p, "Recipients")).child(
                        h_flex()
                            .gap_1p5()
                            .child(
                                choice(p, "to-all", "All players", ev.target != "Viewers")
                                    .on_click(Self::edit_on_click(cx, set_target("All"))),
                            )
                            .child(
                                choice(p, "to-viewers", "Viewers only", ev.target == "Viewers")
                                    .on_click(Self::edit_on_click(cx, set_target("Viewers"))),
                            ),
                    ),
                )
                .child(self.fld(p, "Duration (s)", F::EvDuration))
                .child(field(p, "Text", Some("Rich text"), self.inp(F::Text))),
            "Door" => body
                .child(field(p, "Door", None, self.pick(P::DoorTarget)))
                .child(
                    v_flex().gap_1p5().child(eyebrow(p, "Action")).child(
                        h_flex()
                            .flex_wrap()
                            .gap_1p5()
                            .children(DOOR_ACTIONS.map(|a| {
                                choice(
                                    p,
                                    SharedString::from(format!("door-{a}")),
                                    a,
                                    ev.action == a,
                                )
                                .on_click(Self::edit_on_click(cx, set_action(a)))
                            })),
                    ),
                )
                .when(ev.action == "Lock", |d| {
                    d.child(self.fld(p, "Lock for (s)", F::EvDuration))
                }),
            "Explosion" => body
                .child(self.triple(
                    p,
                    "Position",
                    [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
                ))
                .children(self.room_note(p))
                .child(self.capture_buttons(cx))
                .child(self.switch_row(
                    p,
                    "ev-flag",
                    "Real damage",
                    "Off: effect only",
                    ev.flag,
                    cx,
                    set_flag,
                )),
            "FlickerLights" => body
                .child(field(p, "Room", None, self.pick(P::FlickerTarget)))
                .child(self.fld(p, "Blackout (s)", F::EvDuration)),
            "Warhead" => body.child(v_flex().gap_1p5().child(eyebrow(p, "Action")).child(
                h_flex().gap_1p5().children(WARHEAD_ACTIONS.map(|a| {
                    choice(p, SharedString::from(format!("wh-{a}")), a, ev.action == a)
                        .on_click(Self::edit_on_click(cx, set_action(a)))
                })),
            )),
            "Schematic" => body
                .child(
                    h_flex()
                        .gap_3()
                        .child(self.fld(p, "Schematic", F::Target))
                        .child(
                            field(
                                p,
                                "Remove after (s)",
                                Some("0 = end"),
                                self.inp(F::EvDuration),
                            )
                            .flex_1()
                            .min_w_0(),
                        ),
                )
                .child(self.triple(
                    p,
                    "Position",
                    [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
                ))
                .children(self.room_note(p))
                .child(self.triple(
                    p,
                    "Rotation",
                    [("P", F::Pitch), ("Y", F::Yaw), ("R", F::Roll)],
                ))
                .child(self.capture_buttons(cx)),
            "CustomCue" => body
                .child(field(
                    p,
                    "Cue key",
                    Some("FilmmakerScenePlayer.EventFired"),
                    self.inp(F::Target),
                ))
                .child(field(p, "Payload", None, self.inp(F::Text))),
            kind if STAGE_EVENT_TYPES.contains(&kind) => body
                .when(kind == "Title", |d| d.child(field(p, "Text", None, self.inp(F::Text))))
                .when(!matches!(kind, "Letterbox" | "Punch" | "Smoke" | "Tesla"), |d| {
                    let label = match kind {
                        "ViewerEffect" => "Effect",
                        "Mix" => "Bus (sfx / music)",
                        "Vehicle" => "Actor ids",
                        "Clear" => "What (all / ragdolls / pickups / decals)",
                        _ => "Color",
                    };
                    d.child(self.fld(p, label, F::Target))
                })
                .when(!matches!(kind, "Vehicle" | "Tesla" | "Clear"), |d| {
                    d.child(self.fld(p, "Duration (s)", F::EvDuration))
                })
                .when(matches!(kind, "Smoke" | "Tesla"), |d| {
                    d.child(self.triple(
                        p,
                        "Position",
                        [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
                    ))
                    .children(self.room_note(p))
                    .child(self.capture_buttons(cx))
                })
                .when(!ev.action.is_empty(), |d| {
                    d.child(field(p, "Action", None, tag(p, ev.action.clone())))
                }),
            _ => body,
        };
        body.children(extra_note(p, &ev.extra)).child(disable(
            button("test-event")
                .outline()
                .small()
                .icon(Lucide::Zap)
                .label("Fire in game now")
                .on_click(cx.listener(move |this, _, window, cx| this.test_event(uid, window, cx))),
            !self.online,
        ))
    }

    fn render_audio_form(&self, p: &Palette, uid: u64, cx: &mut Context<Self>) -> Div {
        let Some(a) = self.audio(uid).cloned() else {
            return v_flex();
        };
        let attach = |id: String| {
            move |s: &mut Scene| {
                s.audio
                    .iter_mut()
                    .find(|x| x.uid == uid)
                    .map(|x| x.attach_actor_id = id.clone())
                    .is_some()
            }
        };
        let mut body = v_flex()
            .child(self.time_field(p, "Start (s)", cx))
            .child(field(
                p,
                "Clip",
                Some("ServerContents .ogg"),
                self.pick(P::Clip),
            ))
            .child(self.clip_info(p, &a, cx))
            .child(field(
                p,
                "Stop at (s)",
                Some("empty = plays to the end"),
                self.inp(F::StopAt),
            ))
            .child(
                h_flex()
                    .gap_3()
                    .child(self.fld(p, "Volume", F::Volume))
                    .child(self.fld(p, "Fade in (s)", F::FadeIn)),
            )
            .child(
                self.switch_row(
                    p,
                    "aud-loop",
                    "Loop",
                    "",
                    a.looping,
                    cx,
                    |s, sel, v| match sel {
                        Sel::Audio(u) => s
                            .audio
                            .iter_mut()
                            .find(|x| x.uid == *u)
                            .map(|x| x.looping = v)
                            .is_some(),
                        _ => false,
                    },
                ),
            )
            .child(self.switch_row(
                p,
                "aud-3d",
                "3D sound",
                "Heard from a place instead of everywhere",
                a.is_spatial,
                cx,
                |s, sel, v| {
                    match sel {
                        Sel::Audio(u) => s
                            .audio
                            .iter_mut()
                            .find(|x| x.uid == *u)
                            .map(|x| x.is_spatial = v)
                            .is_some(),
                        _ => false,
                    }
                },
            ));
        if a.is_spatial {
            body = body
                .child(
                    v_flex().gap_1p5().child(eyebrow(p, "Source")).child(
                        h_flex()
                            .flex_wrap()
                            .gap_1p5()
                            .child(
                                choice(
                                    p,
                                    "src-fixed",
                                    "Fixed position",
                                    a.attach_actor_id.is_empty(),
                                )
                                .on_click(Self::edit_on_click(cx, attach(String::new()))),
                            )
                            .children(self.scene.actors.iter().map(|act| {
                                choice(
                                    p,
                                    SharedString::from(format!("src-{}", act.id)),
                                    act.name.clone(),
                                    a.attach_actor_id == act.id,
                                )
                                .on_click(Self::edit_on_click(cx, attach(act.id.clone())))
                            })),
                    ),
                )
                .child(
                    h_flex()
                        .gap_3()
                        .child(self.fld(p, "Min distance", F::MinDist))
                        .child(self.fld(p, "Max distance", F::MaxDist)),
                )
                .when(a.attach_actor_id.is_empty(), |d| {
                    d.child(self.triple(
                        p,
                        "Position",
                        [("X", F::PosX), ("Y", F::PosY), ("Z", F::PosZ)],
                    ))
                    .children(self.room_note(p))
                    .child(self.capture_buttons(cx))
                });
        }
        body
    }

    /// The clip's real length and where it ends on the timeline, with shortcuts for the stop time.
    fn clip_info(&self, p: &Palette, a: &crate::model::AudioCue, cx: &mut Context<Self>) -> Div {
        let uid = a.uid;
        let Some(len) = self.clip_length(&a.clip_path) else {
            let note = match self.waves.get(&a.clip_path) {
                _ if a.clip_path.is_empty() => "No clip",
                Some(super::Wave::Failed) => "Clip length unknown",
                _ => "Reading the clip length…",
            };
            return div().text_size(px(12.)).text_color(p.faint).child(note);
        };
        let ends = a.time + len;
        h_flex()
            .gap_2()
            .items_center()
            .flex_wrap()
            .child(tag(p, format!("{} long", fmt_time(len))))
            .child(
                div()
                    .text_size(px(12.))
                    .text_color(p.muted)
                    .child(if a.looping {
                        "loops".to_string()
                    } else {
                        format!("ends at {}", fmt_time(ends))
                    }),
            )
            .child(div().flex_1())
            .child(
                button("stop-at-playhead")
                    .ghost()
                    .xsmall()
                    .label("Stop here")
                    .tooltip("Stop the cue at the playhead")
                    .on_click(cx.listener(move |this, _, _, cx| {
                        let t = this.time;
                        this.edit(None, cx, |s| {
                            s.audio
                                .iter_mut()
                                .find(|x| x.uid == uid)
                                .map(|x| x.stop_at = Some(t.max(x.time)))
                                .is_some()
                        });
                    })),
            )
            .when(!a.looping, |d| {
                d.child(
                    button("scene-to-clip")
                        .ghost()
                        .xsmall()
                        .label("Fit scene")
                        .tooltip("Make the scene as long as this clip")
                        .on_click(cx.listener(move |this, _, _, cx| {
                            this.edit(None, cx, |s| {
                                s.duration = s.duration.max(ends);
                                true
                            });
                        })),
                )
            })
    }

    fn render_room_form(&self, p: &Palette, uid: u64, cx: &mut Context<Self>) -> Div {
        let Some(r) = self
            .scene
            .room_lights
            .iter()
            .find(|r| r.uid == uid)
            .cloned()
        else {
            return v_flex();
        };
        let viewer_room = self
            .status
            .as_ref()
            .and_then(|s| s.target.as_ref())
            .map(|t| t.room.clone())
            .filter(|r| r != "Unknown");
        let set_tint = |hex: &'static str| {
            move |s: &mut Scene| {
                s.room_lights
                    .iter_mut()
                    .find(|x| x.uid == uid)
                    .map(|x| x.color = hex.into())
                    .is_some()
            }
        };
        v_flex()
            .child(self.time_field(p, "Time (s)", cx))
            .child(field(p, "Room", None, self.pick(P::Room)))
            .when_some(viewer_room, |d, room| {
                d.child(
                    button("use-viewer-room")
                        .ghost()
                        .xsmall()
                        .icon(Lucide::Locate)
                        .label(format!("Use the viewer's room ({room})"))
                        .on_click(cx.listener(move |this, _, _, cx| {
                            let room = room.clone();
                            this.edit(None, cx, |s| {
                                s.room_lights
                                    .iter_mut()
                                    .find(|x| x.uid == uid)
                                    .map(|x| x.room = room)
                                    .is_some()
                            });
                        })),
                )
            })
            .child(self.switch_row(
                p,
                "room-on",
                "Lights on",
                "Off: the room goes dark",
                r.lights_on,
                cx,
                |s, sel, v| {
                    match sel {
                        Sel::RoomLight(u) => s
                            .room_lights
                            .iter_mut()
                            .find(|x| x.uid == *u)
                            .map(|x| x.lights_on = v)
                            .is_some(),
                        _ => false,
                    }
                },
            ))
            .child(field(
                p,
                "Tint",
                Some("#rrggbb, empty = none"),
                self.inp(F::Tint),
            ))
            .child(
                h_flex()
                    .flex_wrap()
                    .gap_1p5()
                    .children(TINT_PRESETS.map(|(hex, name)| {
                        choice(
                            p,
                            SharedString::from(format!("tint-{name}")),
                            name,
                            r.color.eq_ignore_ascii_case(hex),
                        )
                        .on_click(Self::edit_on_click(cx, set_tint(hex)))
                    })),
            )
    }
}

/// The substitute room types of a reference, in the order they are tried.
fn substitute_list(substitute: &str) -> Vec<String> {
    let mut list: Vec<String> = Vec::new();
    for t in substitute.split(',').map(str::trim).filter(|t| !t.is_empty()) {
        if !list.iter().any(|x| x.eq_ignore_ascii_case(t)) {
            list.push(t.to_string());
        }
    }
    list
}
