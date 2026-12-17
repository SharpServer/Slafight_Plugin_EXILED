//! `FilmmakerScene` (`ServerContents/Animations/<name>.scene.json`) as the plugin's Studio bridge serves it.
//!
//! Field names and defaults mirror `FilmmakerScene.cs`; the bridge speaks camelCase JSON.
//! Every timeline item also carries a client-only `uid` so selection survives re-sorting and undo.

use std::sync::atomic::{AtomicU64, Ordering};

use serde::{Deserialize, Serialize};

static NEXT_UID: AtomicU64 = AtomicU64::new(1);

/// Fields this app does not edit (camera rigs, acting cues, stage events…). They are kept as they
/// came and written back on save: without this, opening and saving a scene would strip them.
pub type Extra = serde_json::Map<String, serde_json::Value>;

/// `key value` pairs of the fields that are set, for showing what a scene carries.
pub fn describe_extra(extra: &Extra) -> Vec<(String, String)> {
    use serde_json::Value;
    extra
        .iter()
        .filter_map(|(key, value)| {
            let text = match value {
                Value::Null | Value::Bool(false) => return None,
                Value::String(s) if s.is_empty() => return None,
                Value::Number(n) if n.as_f64() == Some(0.) => return None,
                Value::Array(a) if a.is_empty() => return None,
                Value::Bool(true) => "on".to_string(),
                Value::String(s) => s.clone(),
                Value::Number(n) => fmt_num(n.as_f64().unwrap_or_default() as f32),
                Value::Array(a) => {
                    a.iter().map(|v| v.as_str().map_or_else(|| v.to_string(), str::to_string)).collect::<Vec<_>>().join(", ")
                }
                Value::Object(o) => {
                    o.values().map(|v| fmt_num(v.as_f64().unwrap_or_default() as f32)).collect::<Vec<_>>().join(", ")
                }
            };
            Some((key.clone(), text))
        })
        .collect()
}

pub fn next_uid() -> u64 {
    NEXT_UID.fetch_add(1, Ordering::Relaxed)
}

/// 8 hex chars, like the plugin's `Guid.NewGuid().ToString("N").Substring(0, 8)`.
pub fn short_id() -> String {
    let nanos = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_nanos() as u64)
        .unwrap_or(0);
    let mixed = (nanos ^ next_uid().wrapping_mul(0x9E37_79B9_7F4A_7C15))
        .wrapping_mul(0xBF58_476D_1CE4_E5B9);
    format!("{:08x}", (mixed >> 32) as u32)
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Vec3 {
    pub x: f32,
    pub y: f32,
    pub z: f32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Euler {
    pub pitch: f32,
    pub yaw: f32,
    pub roll: f32,
}

/// How a key is *entered* from the previous key.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(from = "String", into = "String")]
pub enum Blend {
    /// Ease in and out (smoothstep).
    #[default]
    Smooth,
    Linear,
    /// Hold the previous key, then jump to this one.
    Cut,
    /// Start slow, arrive at full speed.
    EaseIn,
    /// Leave at full speed, settle in.
    EaseOut,
    /// Pass through the keys on one curve without stopping at them.
    Spline,
}

impl From<String> for Blend {
    fn from(s: String) -> Self {
        match s.to_ascii_lowercase().as_str() {
            "linear" => Blend::Linear,
            "cut" => Blend::Cut,
            "easein" => Blend::EaseIn,
            "easeout" => Blend::EaseOut,
            "spline" => Blend::Spline,
            _ => Blend::Smooth,
        }
    }
}

impl From<Blend> for String {
    fn from(b: Blend) -> String {
        b.label().to_string()
    }
}

impl Blend {
    pub const ALL: [Blend; 6] = [
        Blend::Smooth,
        Blend::Linear,
        Blend::Cut,
        Blend::EaseIn,
        Blend::EaseOut,
        Blend::Spline,
    ];

    pub fn label(self) -> &'static str {
        match self {
            Blend::Smooth => "Smooth",
            Blend::Linear => "Linear",
            Blend::Cut => "Cut",
            Blend::EaseIn => "EaseIn",
            Blend::EaseOut => "EaseOut",
            Blend::Spline => "Spline",
        }
    }

    /// Progress along the segment, like `SceneMotionPath.Ease` (splines bend the path instead).
    fn ease(self, t: f32) -> f32 {
        match self {
            Blend::Smooth => t * t * (3. - 2. * t),
            Blend::EaseIn => t * t * t,
            Blend::EaseOut => 1. - (1. - t).powi(3),
            Blend::Linear | Blend::Cut | Blend::Spline => t,
        }
    }
}

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct TransformKey {
    #[serde(skip)]
    pub uid: u64,
    pub time: f32,
    pub position: Vec3,
    pub rotation: Euler,
    pub blend: Blend,
    /// The room the position is relative to (filled in on capture). Empty: the scene's anchor
    /// room, or world coordinates.
    pub room: String,
    pub room_ref: String,
    pub look_at: String,
    pub shake: f32,
    pub fov: f32,
    #[serde(flatten)]
    pub extra: Extra,
}

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ActionPin {
    #[serde(skip)]
    pub uid: u64,
    pub time: f32,
    pub path: String,
    #[serde(flatten)]
    pub extra: Extra,
}

impl ActionPin {
    /// The text shown on the timeline pin: the acting cue, or the last part of the DummyAction path.
    pub fn chip_label(&self) -> String {
        let field = |k: &str| self.extra.get(k).and_then(|v| v.as_str()).unwrap_or_default();
        match (field("type"), field("text")) {
            ("", _) => self.path.rsplit('/').next().unwrap_or_default().to_string(),
            (kind, "") => kind.to_string(),
            (kind, text) => format!("{kind}: {text}"),
        }
    }

    pub fn is_cue(&self) -> bool {
        self.extra.get("type").and_then(|v| v.as_str()).is_some_and(|s| !s.is_empty())
    }
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Actor {
    pub id: String,
    pub name: String,
    pub role: String,
    pub items: Vec<String>,
    pub noclip: bool,
    /// Faces where it walks while moving; the keys' rotation counts when it stands.
    pub face_travel: bool,
    pub gait: String,
    pub keys: Vec<TransformKey>,
    pub actions: Vec<ActionPin>,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for Actor {
    fn default() -> Self {
        Self {
            id: short_id(),
            name: "Actor".into(),
            role: "ClassD".into(),
            items: Vec::new(),
            noclip: false,
            face_travel: false,
            gait: "auto".into(),
            keys: Vec::new(),
            actions: Vec::new(),
            extra: Extra::new(),
        }
    }
}

/// One frame of a recorded actor path (see `/api/studio/record/stop`).
#[derive(Clone, Debug, Default, PartialEq, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct PathSample {
    pub time: f32,
    pub position: Vec3,
    pub rotation: Euler,
    pub room: String,
    pub room_key: String,
}

/// Shortest signed difference between two angles in degrees.
fn angle_delta(a: f32, b: f32) -> f32 {
    (b - a + 540.).rem_euclid(360.) - 180.
}

/// Turns a recorded path into as few linear keys as stay within `pos_tol` metres and `ang_tol`
/// degrees of it. A room change always starts a new key (positions are relative to the room).
pub fn simplify_path(samples: &[PathSample], pos_tol: f32, ang_tol: f32) -> Vec<TransformKey> {
    let fits = |a: &PathSample, b: &PathSample, k: &PathSample| {
        let span = (b.time - a.time).max(1e-4);
        let t = ((k.time - a.time) / span).clamp(0., 1.);
        let lerp = |x: f32, y: f32| x + (y - x) * t;
        let (dx, dy, dz) = (
            lerp(a.position.x, b.position.x) - k.position.x,
            lerp(a.position.y, b.position.y) - k.position.y,
            lerp(a.position.z, b.position.z) - k.position.z,
        );
        let ang = |x: f32, y: f32, v: f32| angle_delta(x + angle_delta(x, y) * t, v).abs();
        (dx * dx + dy * dy + dz * dz).sqrt() <= pos_tol
            && ang(a.rotation.yaw, b.rotation.yaw, k.rotation.yaw) <= ang_tol
            && ang(a.rotation.pitch, b.rotation.pitch, k.rotation.pitch) <= ang_tol
    };
    let mut kept: Vec<usize> = Vec::new();
    let mut start = 0;
    while start < samples.len() {
        // One run of samples in the same room.
        let mut end = start;
        while end + 1 < samples.len()
            && samples[end + 1].room == samples[start].room
            && (samples[end + 1].room_key.is_empty() && samples[start].room_key.is_empty()
                || samples[end + 1].room_key == samples[start].room_key)
        {
            end += 1;
        }
        let mut i = start;
        kept.push(i);
        while i < end {
            let mut j = i + 1;
            while j < end && (i + 1..=j).all(|k| fits(&samples[i], &samples[j + 1], &samples[k])) {
                j += 1;
            }
            kept.push(j);
            i = j;
        }
        start = end + 1;
    }
    kept.into_iter()
        .map(|i| {
            let s = &samples[i];
            TransformKey {
                uid: next_uid(),
                time: (s.time * 1000.).round() / 1000.,
                position: s.position,
                rotation: s.rotation,
                blend: Blend::Linear,
                room: s.room.clone(),
                room_ref: s.room_key.clone(),
                ..Default::default()
            }
        })
        .collect()
}

/// The yaw (degrees, Unity convention: 0 = +Z, clockwise from above) that looks from `a` to `b`.
pub fn yaw_toward(a: Vec3, b: Vec3) -> Option<f32> {
    let (dx, dz) = (b.x - a.x, b.z - a.z);
    ((dx * dx + dz * dz).sqrt() > 0.3).then(|| dx.atan2(dz).to_degrees())
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct LightKey {
    #[serde(skip)]
    pub uid: u64,
    pub time: f32,
    pub position: Vec3,
    pub color: String,
    pub intensity: f32,
    pub range: f32,
    pub blend: Blend,
    /// The room the position is relative to (filled in on capture). Empty: the scene's anchor
    /// room, or world coordinates.
    pub room: String,
    pub room_ref: String,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for LightKey {
    fn default() -> Self {
        Self {
            uid: 0,
            time: 0.,
            position: Vec3::default(),
            color: "#ffffff".into(),
            intensity: 300.,
            range: 12.,
            blend: Blend::Smooth,
            room: String::new(),
            room_ref: String::new(),
            extra: Extra::new(),
        }
    }
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct LightTrack {
    pub id: String,
    pub name: String,
    pub shadows: bool,
    pub keys: Vec<LightKey>,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for LightTrack {
    fn default() -> Self {
        Self {
            id: short_id(),
            name: "Key Light".into(),
            shadows: true,
            keys: Vec::new(),
            extra: Extra::new(),
        }
    }
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RoomLight {
    #[serde(skip)]
    pub uid: u64,
    pub id: String,
    pub time: f32,
    pub room: String,
    pub lights_on: bool,
    pub color: String,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for RoomLight {
    fn default() -> Self {
        Self {
            uid: 0,
            id: short_id(),
            time: 0.,
            room: String::new(),
            lights_on: true,
            color: String::new(),
            extra: Extra::new(),
        }
    }
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct AudioCue {
    #[serde(skip)]
    pub uid: u64,
    pub id: String,
    pub time: f32,
    pub clip_path: String,
    pub volume: f32,
    pub fade_in: f32,
    #[serde(rename = "loop")]
    pub looping: bool,
    pub is_spatial: bool,
    pub max_distance: f32,
    pub min_distance: f32,
    pub attach_actor_id: String,
    pub position: Vec3,
    pub stop_at: Option<f32>,
    /// The room the position is relative to (filled in on capture). Empty: the scene's anchor
    /// room, or world coordinates.
    pub room: String,
    pub room_ref: String,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for AudioCue {
    fn default() -> Self {
        Self {
            uid: 0,
            id: short_id(),
            time: 0.,
            clip_path: String::new(),
            volume: 1.,
            fade_in: 0.,
            looping: false,
            is_spatial: false,
            max_distance: 35.,
            min_distance: 1.,
            attach_actor_id: String::new(),
            position: Vec3::default(),
            stop_at: None,
            room: String::new(),
            room_ref: String::new(),
            extra: Extra::new(),
        }
    }
}

/// Screen and stage effects (`FilmmakerStage`). Their strength travels in `value`.
pub const STAGE_EVENT_TYPES: [&str; 11] = [
    "Title",
    "Fade",
    "Flash",
    "Letterbox",
    "Punch",
    "ViewerEffect",
    "Mix",
    "Vehicle",
    "Tesla",
    "Smoke",
    "Clear",
];
pub const EVENT_TYPES: [&str; 9] = [
    "Cassie",
    "Hint",
    "Broadcast",
    "Door",
    "Explosion",
    "FlickerLights",
    "Warhead",
    "Schematic",
    "CustomCue",
];
pub const DOOR_ACTIONS: [&str; 6] = ["Open", "Close", "Lock", "Unlock", "Break", "Repair"];
pub const WARHEAD_ACTIONS: [&str; 4] = ["Start", "Stop", "Lock", "Unlock"];

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct GameEvent {
    #[serde(skip)]
    pub uid: u64,
    pub id: String,
    pub time: f32,
    #[serde(rename = "type")]
    pub kind: String,
    pub label: String,
    pub text: String,
    pub subtitle: String,
    pub target: String,
    pub action: String,
    pub duration: f32,
    pub flag: bool,
    pub position: Vec3,
    pub rotation: Euler,
    pub scale: Vec3,
    /// The room the position is relative to (filled in on capture). Empty: the scene's anchor
    /// room, or world coordinates.
    pub room: String,
    pub room_ref: String,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for GameEvent {
    fn default() -> Self {
        Self {
            uid: 0,
            id: short_id(),
            time: 0.,
            kind: "Hint".into(),
            label: String::new(),
            text: String::new(),
            subtitle: String::new(),
            target: String::new(),
            action: String::new(),
            duration: 5.,
            flag: false,
            position: Vec3::default(),
            rotation: Euler::default(),
            scale: Vec3 {
                x: 1.,
                y: 1.,
                z: 1.,
            },
            room: String::new(),
            room_ref: String::new(),
            extra: Extra::new(),
        }
    }
}

impl GameEvent {
    /// Defaults that make a freshly switched event type immediately usable.
    pub fn apply_kind_defaults(&mut self, kind: &str) {
        self.kind = kind.to_string();
        match kind {
            "Hint" | "Broadcast" => {
                if self.target != "Viewers" {
                    self.target = "All".into();
                }
                if self.duration <= 0. {
                    self.duration = 5.;
                }
            }
            "Door" => {
                if !DOOR_ACTIONS.contains(&self.action.as_str()) {
                    self.action = "Open".into();
                }
                if self.target.is_empty() {
                    self.target = "All".into();
                }
            }
            "Warhead" => {
                if !WARHEAD_ACTIONS.contains(&self.action.as_str()) {
                    self.action = "Start".into();
                }
            }
            "FlickerLights" => {
                if self.target.is_empty() {
                    self.target = "All".into();
                }
                if self.duration <= 0. {
                    self.duration = 4.;
                }
            }
            _ => {}
        }
    }

    /// How long the event lasts in game, for kinds whose `duration` sets that.
    pub fn span(&self) -> Option<f32> {
        match self.kind.as_str() {
            "Hint" => Some(self.duration.max(0.5)),
            "Broadcast" => Some(self.duration.round().clamp(1., 60.)),
            "FlickerLights" => Some(self.duration.max(0.2)),
            // 0 keeps the schematic until the scene ends.
            "Schematic" => Some(self.duration.max(0.)),
            "Door" if self.action.eq_ignore_ascii_case("Lock") => Some(if self.duration > 0. {
                self.duration
            } else {
                30.
            }),
            "Title" | "Fade" | "Flash" | "Letterbox" | "Punch" | "Smoke" | "ViewerEffect"
            | "Mix" => Some(self.duration.max(0.)),
            _ => None,
        }
    }

    /// Sets how long the event lasts, kept to what the game does with `duration`.
    pub fn set_span(&mut self, v: f32) {
        let v = (v * 1000.).round() / 1000.;
        self.duration = match self.kind.as_str() {
            "Hint" => v.max(0.5),
            "Broadcast" => v.round().clamp(1., 60.),
            "FlickerLights" => v.max(0.2),
            "Door" => v.max(0.1),
            _ => v.max(0.),
        };
    }

    /// The text shown on the timeline chip.
    pub fn chip_label(&self) -> String {
        if !self.label.trim().is_empty() {
            return self.label.clone();
        }
        match self.kind.as_str() {
            "Title" if !self.text.trim().is_empty() => self.text.replace('\n', " / "),
            "Vehicle" if !self.action.is_empty() => self.action.clone(),
            kind if STAGE_EVENT_TYPES.contains(&kind) => self.kind.clone(),
            "Door" | "Warhead" if !self.action.is_empty() => {
                if self.target.is_empty() || self.kind == "Warhead" {
                    format!("{} {}", self.kind, self.action)
                } else {
                    format!("{} {}", self.target, self.action)
                }
            }
            _ if !self.target.is_empty() && !matches!(self.target.as_str(), "All" | "Viewers") => {
                format!("{} · {}", self.kind, self.target)
            }
            _ => self.kind.clone(),
        }
    }
}

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Marker {
    #[serde(skip)]
    pub uid: u64,
    pub time: f32,
    pub label: String,
    #[serde(flatten)]
    pub extra: Extra,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Scene {
    pub format_version: i32,
    pub name: String,
    pub created_by: String,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub updated_utc: Option<String>,
    pub duration: f32,
    #[serde(rename = "loop")]
    pub looping: bool,
    pub anchor_room: String,
    pub room_fallback: String,
    pub room_refs: Vec<RoomRef>,
    pub camera_keys: Vec<TransformKey>,
    pub actors: Vec<Actor>,
    pub lights: Vec<LightTrack>,
    pub room_lights: Vec<RoomLight>,
    pub audio: Vec<AudioCue>,
    pub events: Vec<GameEvent>,
    pub markers: Vec<Marker>,
    #[serde(flatten)]
    pub extra: Extra,
}

impl Default for Scene {
    fn default() -> Self {
        Self {
            format_version: 3,
            name: "UntitledScene".into(),
            created_by: String::new(),
            updated_utc: None,
            duration: 15.,
            looping: false,
            anchor_room: String::new(),
            room_fallback: "skip".into(),
            room_refs: Vec::new(),
            camera_keys: Vec::new(),
            actors: Vec::new(),
            lights: Vec::new(),
            room_lights: Vec::new(),
            audio: Vec::new(),
            events: Vec::new(),
            markers: Vec::new(),
            extra: Extra::new(),
        }
    }
}

fn by_time<T>(get: impl Fn(&T) -> f32) -> impl FnMut(&T, &T) -> std::cmp::Ordering {
    move |a, b| get(a).total_cmp(&get(b))
}

fn fill(uid: &mut u64) {
    if *uid == 0 {
        *uid = next_uid();
    }
}

impl Scene {
    pub fn new(name: &str) -> Self {
        Self {
            name: name.to_string(),
            ..Default::default()
        }
    }

    /// Gives every element that only names a room type (saved before room references existed) a
    /// type-only reference, so a fallback can be set per room. Positions do not change, and the
    /// element keeps resolving the way it did (by type). Returns how many elements changed.
    pub fn convert_legacy_rooms(&mut self) -> usize {
        let mut legacy: Vec<String> = Vec::new();
        self.for_each_room_mut(|room, reference| {
            if !room.is_empty() && reference.is_empty() && !legacy.contains(room) {
                legacy.push(room.clone());
            }
        });
        let ids: Vec<(String, String)> = legacy
            .into_iter()
            .map(|kind| {
                let id = self.merge_room_ref(RoomRef::type_only(&kind));
                (kind, id)
            })
            .collect();
        let mut changed = 0;
        self.for_each_room_mut(|room, reference| {
            if reference.is_empty()
                && let Some((_, id)) = ids.iter().find(|(kind, _)| kind == room)
            {
                *reference = id.clone();
                changed += 1;
            }
        });
        changed
    }

    /// Elements that still only name a room type.
    pub fn legacy_room_count(&self) -> usize {
        let keys = self
            .camera_keys
            .iter()
            .chain(self.actors.iter().flat_map(|a| &a.keys))
            .map(|k| (&k.room, &k.room_ref));
        let lights = self.lights.iter().flat_map(|l| &l.keys).map(|k| (&k.room, &k.room_ref));
        let events = self.events.iter().map(|e| (&e.room, &e.room_ref));
        let audio = self.audio.iter().map(|a| (&a.room, &a.room_ref));
        keys.chain(lights).chain(events).chain(audio).filter(|(room, r)| !room.is_empty() && r.is_empty()).count()
    }

    /// Every positioned element's `(room, room_ref)`.
    fn for_each_room_mut(&mut self, mut f: impl FnMut(&String, &mut String)) {
        for k in &mut self.camera_keys {
            f(&k.room, &mut k.room_ref);
        }
        for a in &mut self.actors {
            for k in &mut a.keys {
                f(&k.room, &mut k.room_ref);
            }
        }
        for l in &mut self.lights {
            for k in &mut l.keys {
                f(&k.room, &mut k.room_ref);
            }
        }
        for e in &mut self.events {
            f(&e.room, &mut e.room_ref);
        }
        for a in &mut self.audio {
            f(&a.room, &mut a.room_ref);
        }
    }

    pub fn merge_room_ref(&mut self, mut reference: RoomRef) -> String {
        if let Some(existing) = self.room_refs.iter().find(|r| {
            r.kind == reference.kind && r.coords == reference.coords && r.yaw == reference.yaw
        }) {
            return existing.id.clone();
        }
        let mut n = 1;
        while self.room_refs.iter().any(|r| r.id == format!("r{n}")) {
            n += 1;
        }
        reference.id = format!("r{n}");
        let id = reference.id.clone();
        self.room_refs.push(reference);
        id
    }

    pub fn prune_room_refs(&mut self) {
        let mut used = std::collections::HashSet::new();
        used.extend(
            self.camera_keys
                .iter()
                .map(|k| k.room_ref.as_str())
                .filter(|s| !s.is_empty()),
        );
        for actor in &self.actors {
            used.extend(
                actor
                    .keys
                    .iter()
                    .map(|k| k.room_ref.as_str())
                    .filter(|s| !s.is_empty()),
            );
        }
        for light in &self.lights {
            used.extend(
                light
                    .keys
                    .iter()
                    .map(|k| k.room_ref.as_str())
                    .filter(|s| !s.is_empty()),
            );
        }
        used.extend(
            self.audio
                .iter()
                .map(|a| a.room_ref.as_str())
                .filter(|s| !s.is_empty()),
        );
        used.extend(
            self.events
                .iter()
                .map(|e| e.room_ref.as_str())
                .filter(|s| !s.is_empty()),
        );
        self.room_refs.retain(|r| used.contains(r.id.as_str()));
    }

    /// Sorts every track by time, clamps times, assigns missing uids and grows `duration` to fit,
    /// like `FilmmakerScene.Normalize()` on the plugin side.
    pub fn normalize(&mut self) {
        for k in &mut self.camera_keys {
            k.time = k.time.max(0.);
            fill(&mut k.uid);
        }
        self.camera_keys.sort_by(by_time(|k: &TransformKey| k.time));
        for a in &mut self.actors {
            if a.id.is_empty() {
                a.id = short_id();
            }
            for k in &mut a.keys {
                k.time = k.time.max(0.);
                fill(&mut k.uid);
            }
            for p in &mut a.actions {
                p.time = p.time.max(0.);
                fill(&mut p.uid);
            }
            a.keys.sort_by(by_time(|k: &TransformKey| k.time));
            a.actions.sort_by(by_time(|k: &ActionPin| k.time));
        }
        for l in &mut self.lights {
            if l.id.is_empty() {
                l.id = short_id();
            }
            for k in &mut l.keys {
                k.time = k.time.max(0.);
                fill(&mut k.uid);
            }
            l.keys.sort_by(by_time(|k: &LightKey| k.time));
        }
        for r in &mut self.room_lights {
            r.time = r.time.max(0.);
            fill(&mut r.uid);
        }
        for a in &mut self.audio {
            a.time = a.time.max(0.);
            fill(&mut a.uid);
        }
        for e in &mut self.events {
            e.time = e.time.max(0.);
            fill(&mut e.uid);
        }
        for marker in &mut self.markers {
            marker.time = marker.time.max(0.);
            fill(&mut marker.uid);
        }
        self.markers.sort_by(by_time(|m: &Marker| m.time));
        self.room_lights.sort_by(by_time(|k: &RoomLight| k.time));
        self.audio.sort_by(by_time(|k: &AudioCue| k.time));
        self.events.sort_by(by_time(|k: &GameEvent| k.time));
        self.duration = self.duration.max(self.content_end()).max(1.);
    }

    /// The time of the last key, pin, cue or event.
    pub fn content_end(&self) -> f32 {
        let mut end = 0f32;
        let mut see = |t: f32| end = end.max(t);
        self.camera_keys.iter().for_each(|k| see(k.time));
        for a in &self.actors {
            a.keys.iter().for_each(|k| see(k.time));
            a.actions.iter().for_each(|k| see(k.time));
        }
        for l in &self.lights {
            l.keys.iter().for_each(|k| see(k.time));
        }
        self.room_lights.iter().for_each(|k| see(k.time));
        self.audio
            .iter()
            .for_each(|a| see(a.stop_at.unwrap_or(a.time)));
        self.events.iter().for_each(|k| see(k.time));
        self.markers.iter().for_each(|k| see(k.time));
        end
    }

    pub fn actor(&self, id: &str) -> Option<&Actor> {
        self.actors.iter().find(|a| a.id == id)
    }

    pub fn actor_mut(&mut self, id: &str) -> Option<&mut Actor> {
        self.actors.iter_mut().find(|a| a.id == id)
    }

    pub fn light(&self, id: &str) -> Option<&LightTrack> {
        self.lights.iter().find(|a| a.id == id)
    }

    pub fn light_mut(&mut self, id: &str) -> Option<&mut LightTrack> {
        self.lights.iter_mut().find(|a| a.id == id)
    }

    /// Every time something happens: keys, pins, cues (start and stop), events.
    pub fn item_times(&self) -> Vec<f32> {
        let mut out: Vec<f32> = self.camera_keys.iter().map(|k| k.time).collect();
        for a in &self.actors {
            out.extend(a.keys.iter().map(|k| k.time));
            out.extend(a.actions.iter().map(|k| k.time));
        }
        for l in &self.lights {
            out.extend(l.keys.iter().map(|k| k.time));
        }
        out.extend(self.room_lights.iter().map(|k| k.time));
        out.extend(self.events.iter().map(|k| k.time));
        out.extend(self.markers.iter().map(|k| k.time));
        for a in &self.audio {
            out.push(a.time);
            out.extend(a.stop_at);
        }
        out.sort_by(f32::total_cmp);
        out.dedup_by(|a, b| (*a - *b).abs() < 1e-4);
        out
    }

    pub fn item_count(&self) -> usize {
        self.camera_keys.len()
            + self
                .actors
                .iter()
                .map(|a| a.keys.len() + a.actions.len())
                .sum::<usize>()
            + self.lights.iter().map(|l| l.keys.len()).sum::<usize>()
            + self.room_lights.len()
            + self.audio.len()
            + self.events.len()
    }
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RoomRef {
    pub id: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub zone: String,
    pub coords: RoomCell,
    pub yaw: i32,
    pub landmarks: Vec<RoomLandmark>,
    pub neighbors: Vec<String>,
    pub fallback: String,
    pub substitute: String,
    pub on_tie: String,
    #[serde(flatten)]
    pub extra: Extra,
}

/// A room's cell in the facility grid (`RoomIdentifier.MainCoords`). Integers on the wire: the
/// plugin reads them as `int`, and Newtonsoft rejects `3.0` for an `int`.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct RoomCell {
    pub x: i32,
    pub y: i32,
    pub z: i32,
}

/// Grid cell of a type-only room reference: no real cell, so it never matches exactly.
pub const UNPINNED_CELL: i32 = -10000;

impl RoomRef {
    /// A reference that only knows the room type (converted from a legacy element). It resolves to
    /// the room of that type (the first one when the map has several) and follows the fallback.
    pub fn type_only(kind: &str) -> Self {
        Self {
            kind: kind.to_string(),
            coords: RoomCell { x: UNPINNED_CELL, y: UNPINNED_CELL, z: UNPINNED_CELL },
            ..Default::default()
        }
    }

    pub fn is_type_only(&self) -> bool {
        self.coords.x == UNPINNED_CELL && self.landmarks.is_empty() && self.neighbors.is_empty()
    }
}

impl Default for RoomRef {
    fn default() -> Self {
        Self {
            id: String::new(),
            kind: String::new(),
            zone: String::new(),
            coords: RoomCell::default(),
            yaw: 0,
            landmarks: vec![],
            neighbors: vec![],
            fallback: "inherit".into(),
            substitute: String::new(),
            on_tie: "nearest".into(),
            extra: Extra::new(),
        }
    }
}

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RoomLandmark {
    #[serde(rename = "type")]
    pub kind: String,
    pub hops: i32,
}

/// A pose: position plus rotation.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Pose {
    pub position: Vec3,
    pub rotation: Euler,
}

impl TransformKey {
    pub fn pose(&self) -> Pose {
        Pose {
            position: self.position,
            rotation: self.rotation,
        }
    }
}

impl Pose {
    /// Same spot and direction, within a centimetre / a tenth of a degree.
    pub fn same_as(&self, o: &Pose) -> bool {
        let p = (self.position.x - o.position.x).abs() < 0.01
            && (self.position.y - o.position.y).abs() < 0.01
            && (self.position.z - o.position.z).abs() < 0.01;
        let ang = |a: f32, b: f32| ((a - b + 540.).rem_euclid(360.) - 180.).abs() < 0.1;
        p && ang(self.rotation.pitch, o.rotation.pitch)
            && ang(self.rotation.yaw, o.rotation.yaw)
            && ang(self.rotation.roll, o.rotation.roll)
    }
}

/// What a segment between two consecutive keys does on screen.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Segment {
    /// The previous pose stays (a hold before a cut, or two identical keys).
    Still,
    /// The pose moves toward the next key.
    Move(Blend),
}

/// Segment kinds for keys sorted by time; `out[i]` spans `keys[i]` → `keys[i + 1]`.
/// Matches `FilmmakerScenePlayer.TryEvaluateTransform`: a key's blend says how it is entered.
pub fn segments(keys: &[TransformKey]) -> Vec<Segment> {
    keys.windows(2)
        .map(|w| match w[1].blend {
            Blend::Cut => Segment::Still,
            _ if w[0].room == w[1].room && w[0].pose().same_as(&w[1].pose()) => Segment::Still,
            b => Segment::Move(b),
        })
        .collect()
}

/// The pose at `time`, with the plugin's interpolation (lerp position, shortest-path angles).
pub fn evaluate(keys: &[TransformKey], time: f32) -> Option<Pose> {
    // Exactly on a key: that key; of keys stacked at one time (arrive, then cut), the last.
    if let Some(k) = keys.iter().rev().find(|k| (k.time - time).abs() < 5e-4) {
        return Some(k.pose());
    }
    let first = keys.first()?;
    let last = keys.last()?;
    if keys.len() == 1 || time <= first.time {
        return Some(first.pose());
    }
    if time >= last.time {
        return Some(last.pose());
    }
    for w in keys.windows(2) {
        let (a, b) = (&w[0], &w[1]);
        if time < a.time || time > b.time {
            continue;
        }
        if b.blend == Blend::Cut {
            return Some(if (time - b.time).abs() < 1e-4 {
                b.pose()
            } else {
                a.pose()
            });
        }
        let span = (b.time - a.time).max(1e-4);
        let t = b.blend.ease(((time - a.time) / span).clamp(0., 1.));
        let lerp = |x: f32, y: f32| x + (y - x) * t;
        let alerp = |x: f32, y: f32| x + (((y - x + 540.).rem_euclid(360.)) - 180.) * t;
        return Some(Pose {
            position: Vec3 {
                x: lerp(a.position.x, b.position.x),
                y: lerp(a.position.y, b.position.y),
                z: lerp(a.position.z, b.position.z),
            },
            rotation: Euler {
                pitch: alerp(a.rotation.pitch, b.rotation.pitch),
                yaw: alerp(a.rotation.yaw, b.rotation.yaw),
                roll: alerp(a.rotation.roll, b.rotation.roll),
            },
        });
    }
    Some(last.pose())
}

/// `mm:ss.cc`.
pub fn fmt_time(sec: f32) -> String {
    let s = sec.max(0.);
    let m = (s / 60.).floor() as u32;
    format!("{m:02}:{:05.2}", s - m as f32 * 60.)
}

/// Parses `12.5`, `1:05.25` or `01:05.25` into seconds.
pub fn parse_time(text: &str) -> Option<f32> {
    let t = text.trim().replace(',', ".");
    let v = match t.split_once(':') {
        Some((m, s)) => m.trim().parse::<f32>().ok()? * 60. + s.trim().parse::<f32>().ok()?,
        None => t.parse::<f32>().ok()?,
    };
    (v.is_finite() && v >= 0.).then_some(v)
}

/// A float for an input field: trimmed trailing zeros, at most 3 decimals.
pub fn fmt_num(v: f32) -> String {
    let s = format!("{:.3}", v);
    let s = s.trim_end_matches('0').trim_end_matches('.');
    if s == "-0" { "0".into() } else { s.to_string() }
}

/// Parses a `#rrggbb` color.
pub fn parse_hex(s: &str) -> Option<u32> {
    let h = s.trim().trim_start_matches('#');
    (h.len() == 6)
        .then(|| u32::from_str_radix(h, 16).ok())
        .flatten()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn keeps_fields_it_does_not_edit() {
        let json = r##"{"name":"t","futureField":7,
            "cameraKeys":[{"time":1.0,"blend":"EaseOut","follow":"a1","followHeading":true,"lookOffset":{"x":0.5,"y":0.0,"z":-1.0},"handheld":0.4}],
            "actors":[{"id":"a1","locomotion":"puppet","actions":[{"time":2.0,"path":"","type":"cast","text":"Scp953","items":["GunE11SR"]}]}],
            "events":[{"time":3.0,"type":"Title","text":"A\nB","value":118.0}]}"##;
        let mut scene: Scene = serde_json::from_str(json).unwrap();
        scene.normalize();
        assert_eq!(scene.camera_keys[0].blend, Blend::EaseOut);
        assert_eq!(scene.actors[0].actions[0].chip_label(), "cast: Scp953");
        assert_eq!(scene.events[0].chip_label(), "A / B");
        let out = serde_json::to_value(&scene).unwrap();
        assert_eq!(out["futureField"], 7);
        assert_eq!(out["cameraKeys"][0]["blend"], "EaseOut");
        assert_eq!(out["cameraKeys"][0]["follow"], "a1");
        assert_eq!(out["cameraKeys"][0]["lookOffset"]["x"], 0.5);
        assert_eq!(out["actors"][0]["locomotion"], "puppet");
        assert_eq!(out["actors"][0]["actions"][0]["items"][0], "GunE11SR");
        assert_eq!(out["events"][0]["value"], 118.0);
        assert!(out["actors"][0]["actions"][0].get("extra").is_none());
    }

    #[test]
    fn converts_legacy_rooms_per_type() {
        let mut s = Scene::new("t");
        let k = |room: &str| TransformKey { room: room.into(), ..Default::default() };
        s.camera_keys = vec![k("HczStraight"), k(""), k("Hcz079"), k("HczStraight")];
        s.actors = vec![Actor { keys: vec![k("HczStraight")], ..Default::default() }];
        s.room_refs.push(RoomRef { id: "r1".into(), kind: "HczStraight".into(), ..Default::default() });
        assert_eq!(s.legacy_room_count(), 4);
        assert_eq!(s.convert_legacy_rooms(), 4);
        assert_eq!(s.legacy_room_count(), 0);
        // A pinned ref of the same type is not reused; one type-only ref per type is added.
        assert_eq!(s.room_refs.len(), 3);
        let straight = s.camera_keys[0].room_ref.clone();
        assert_ne!(straight, "r1");
        assert_eq!(s.camera_keys[3].room_ref, straight);
        assert_eq!(s.actors[0].keys[0].room_ref, straight);
        assert!(s.camera_keys[1].room_ref.is_empty());
        assert!(s.room_refs.iter().find(|r| r.id == straight).unwrap().is_type_only());
        assert_eq!(s.convert_legacy_rooms(), 0);
    }

    fn key(t: f32, x: f32, blend: Blend) -> TransformKey {
        TransformKey {
            uid: 0,
            time: t,
            position: Vec3 { x, y: 0., z: 0. },
            rotation: Euler::default(),
            blend,
            room: String::new(),
            ..Default::default()
        }
    }

    #[test]
    fn hold_cut_hold_smooth() {
        // 0s A, 3.5s cut to B, 5s smooth to C: A until 3.5, B at 3.5, then easing to C.
        let keys = [
            key(0., 0., Blend::Smooth),
            key(3.5, 10., Blend::Cut),
            key(5., 20., Blend::Smooth),
        ];
        assert_eq!(evaluate(&keys, 2.).unwrap().position.x, 0.);
        assert_eq!(evaluate(&keys, 3.5).unwrap().position.x, 10.);
        let mid = evaluate(&keys, 4.25).unwrap().position.x;
        assert!((mid - 15.).abs() < 1e-3);
        assert_eq!(
            segments(&keys),
            vec![Segment::Still, Segment::Move(Blend::Smooth)]
        );
    }

    #[test]
    fn cut_stacked_on_a_key() {
        // Ease into B at 2s, then cut to C at the same instant; normalize keeps that order.
        let mut s = Scene::new("t");
        s.camera_keys = vec![
            key(2., 50., Blend::Cut),
            key(0., 0., Blend::Smooth),
            key(4., 60., Blend::Linear),
        ];
        s.camera_keys.insert(1, key(2., 10., Blend::Smooth));
        s.camera_keys.swap(0, 1); // B before C, both at 2s, out of time order overall
        s.normalize();
        let xs: Vec<f32> = s.camera_keys.iter().map(|k| k.position.x).collect();
        assert_eq!(xs, vec![0., 10., 50., 60.]);
        let keys = &s.camera_keys;
        let before = evaluate(keys, 1.999).unwrap().position.x;
        assert!((before - 10.).abs() < 0.01);
        assert_eq!(evaluate(keys, 2.).unwrap().position.x, 50.);
        assert!((evaluate(keys, 3.).unwrap().position.x - 55.).abs() < 1e-3);
    }

    #[test]
    fn simplifies_a_recorded_walk() {
        let s = |t: f32, x: f32, z: f32, room: &str| PathSample {
            time: t,
            position: Vec3 { x, y: 1., z },
            rotation: Euler::default(),
            room: room.into(),
            room_key: String::new(),
        };
        // Straight along x for 2 s, then a right angle along z for 1 s, then into another room.
        let mut path: Vec<PathSample> = (0..=40)
            .map(|i| s(i as f32 * 0.05, i as f32 * 0.1, 0., "A"))
            .collect();
        path.extend((1..=20).map(|i| s(2. + i as f32 * 0.05, 4., i as f32 * 0.1, "A")));
        path.extend((1..=10).map(|i| s(3. + i as f32 * 0.05, 0., i as f32 * 0.1, "B")));
        let keys = simplify_path(&path, 0.05, 3.);
        let times: Vec<f32> = keys.iter().map(|k| k.time).collect();
        assert_eq!(times, vec![0., 2., 3., 3.05, 3.5]);
        assert!(keys.iter().all(|k| k.blend == Blend::Linear));
        assert_eq!(keys[3].room, "B");
        // Every sample stays on the simplified path.
        for p in &path {
            let room_keys: Vec<TransformKey> =
                keys.iter().filter(|k| k.room == p.room).cloned().collect();
            let at = evaluate(&room_keys, p.time).unwrap().position;
            assert!(
                (at.x - p.position.x).abs() < 0.051 && (at.z - p.position.z).abs() < 0.051,
                "{} drifted",
                p.time
            );
        }
        assert_eq!(
            yaw_toward(
                Vec3::default(),
                Vec3 {
                    x: 1.,
                    y: 0.,
                    z: 0.
                }
            ),
            Some(90.)
        );
    }

    #[test]
    fn room_ref_merge_reuses_instance_and_prune_removes_unused() {
        let mut scene = Scene::new("test");
        let mut reference = RoomRef {
            kind: "HczStraight".into(),
            coords: RoomCell { x: 3, y: 0, z: 5 },
            yaw: 90,
            ..Default::default()
        };
        // The plugin reads the cell as ints: it must serialize without a fraction.
        let json = serde_json::to_string(&reference).unwrap();
        assert!(json.contains(r#""coords":{"x":3,"y":0,"z":5}"#), "{json}");
        let first = scene.merge_room_ref(reference.clone());
        assert_eq!(scene.merge_room_ref(reference.clone()), first);
        reference.coords.z = 6;
        let second = scene.merge_room_ref(reference);
        assert_eq!((&first[..], &second[..]), ("r1", "r2"));
        scene.camera_keys.push(TransformKey {
            room_ref: first.clone(),
            ..Default::default()
        });
        scene.prune_room_refs();
        assert_eq!(
            scene
                .room_refs
                .iter()
                .map(|r| r.id.as_str())
                .collect::<Vec<_>>(),
            vec!["r1"]
        );
    }

    #[test]
    fn simplify_splits_adjacent_same_type_rooms_by_room_key() {
        let mut path: Vec<PathSample> = (0..=4)
            .map(|i| PathSample {
                time: i as f32,
                position: Vec3 {
                    x: i as f32,
                    y: 0.,
                    z: 0.,
                },
                room: "HczStraight".into(),
                room_key: "room-a".into(),
                ..Default::default()
            })
            .collect();
        path.extend((5..=9).map(|i| PathSample {
            time: i as f32,
            position: Vec3 {
                x: i as f32,
                y: 0.,
                z: 0.,
            },
            room: "HczStraight".into(),
            room_key: "room-b".into(),
            ..Default::default()
        }));
        let keys = simplify_path(&path, 0.05, 3.);
        assert_eq!(keys.iter().filter(|k| k.room_ref == "room-a").count(), 2);
        assert_eq!(keys.iter().filter(|k| k.room_ref == "room-b").count(), 2);
    }

    #[test]
    fn identical_keys_are_still() {
        let keys = [key(0., 1., Blend::Smooth), key(2., 1., Blend::Linear)];
        assert_eq!(segments(&keys), vec![Segment::Still]);
        // The same numbers in another room are a different place.
        let mut moved = keys.clone();
        moved[1].room = "Hcz049".into();
        assert_eq!(segments(&moved), vec![Segment::Move(Blend::Linear)]);
    }

    #[test]
    fn roundtrips_plugin_json() {
        let json = r#"{"formatVersion":1,"name":"Lobby","duration":12,"loop":true,"anchorRoom":"Surface",
            "cameraKeys":[{"time":1.5,"position":{"x":1,"y":2,"z":3},"rotation":{"pitch":5,"yaw":90,"roll":0},"blend":"cut"}],
            "audio":[{"id":"a1","time":0,"clipPath":"x.ogg","loop":true,"stopAt":null}],
            "events":[{"id":"e1","time":2,"type":"Door","action":"Open"}],
            "updatedUtc":"2026-12-10T00:00:00Z"}"#;
        let mut s: Scene = serde_json::from_str(json).unwrap();
        s.normalize();
        assert_eq!(s.camera_keys[0].blend, Blend::Cut);
        assert!(s.audio[0].looping);
        assert_eq!(s.events[0].kind, "Door");
        let out = serde_json::to_value(&s).unwrap();
        assert_eq!(out["cameraKeys"][0]["blend"], "Cut");
        assert_eq!(out["loop"], true);
        assert_eq!(out["events"][0]["type"], "Door");
        assert!(out["cameraKeys"][0].get("uid").is_none());
    }

    #[test]
    fn formats() {
        assert_eq!(fmt_time(65.25), "01:05.25");
        assert_eq!(fmt_num(1.5), "1.5");
        assert_eq!(fmt_num(2.0), "2");
        assert_eq!(fmt_num(-0.0001), "0");
        assert_eq!(parse_hex("#ff8800"), Some(0xff8800));
        assert_eq!(parse_time("1:05.25"), Some(65.25));
        assert_eq!(parse_time("12,5"), Some(12.5));
        assert_eq!(parse_time("-1"), None);
    }
}
