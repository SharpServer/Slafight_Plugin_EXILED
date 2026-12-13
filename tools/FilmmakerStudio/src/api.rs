//! Blocking client for the plugin's Studio bridge (`slc cs studio start`, `127.0.0.1:7799`).
//! Call it from background tasks only.

use std::{
    path::PathBuf,
    sync::{Arc, Mutex},
    time::Duration,
};

use serde::{Deserialize, Serialize, de::DeserializeOwned};
use serde_json::json;

use crate::model::{Euler, GameEvent, PathSample, RoomRef, Scene, Vec3};

pub const DEFAULT_SERVER: &str = "http://127.0.0.1:7799";

#[derive(Clone)]
pub struct Api {
    base: String,
    agent: ureq::Agent,
    token: Arc<Mutex<TokenConfig>>,
}

#[derive(Clone, Default)]
struct TokenConfig {
    override_token: String,
    token_file: String,
}

pub fn default_token_file() -> String {
    dirs::config_dir()
        .unwrap_or_else(|| PathBuf::from("~/.config"))
        .join("EXILED/Configs/Slafight_Plugin_EXILED/animations/.studio-token")
        .to_string_lossy()
        .into_owned()
}

pub fn resolve_token(override_token: &str, token_file: &str) -> String {
    if !override_token.trim().is_empty() {
        return override_token.trim().to_owned();
    }
    let path = if token_file.trim().is_empty() {
        default_token_file()
    } else {
        token_file.trim().to_owned()
    };
    std::fs::read_to_string(path)
        .unwrap_or_default()
        .trim()
        .to_owned()
}

/// Any bridge reply: `ok` plus an optional message or error.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Reply {
    pub ok: bool,
    pub message: Option<String>,
    pub error: Option<String>,
}

impl Reply {
    pub fn into_result(self) -> Result<String, String> {
        if self.ok {
            Ok(self.message.unwrap_or_default())
        } else {
            Err(self
                .error
                .or(self.message)
                .unwrap_or_else(|| "The bridge refused the request".into()))
        }
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct PlayerInfo {
    pub id: i32,
    pub nickname: String,
    pub role: String,
    pub room: String,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct TargetPose {
    pub id: i32,
    pub nickname: String,
    pub role: String,
    pub room: String,
    /// The viewer's room exists once in this map, so poses captured there survive new seeds.
    pub room_unique: bool,
    pub position: Vec3,
    pub rotation: Euler,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Status {
    pub protocol: u32,
    pub round_state: String,
    pub active_lobby_animation: Option<String>,
    pub preview_playing: bool,
    pub preview_time: f32,
    /// Path recording: "idle", "armed" (waiting for the viewer to move), "recording" or "done".
    pub recording: String,
    pub target: Option<TargetPose>,
    pub players: Vec<PlayerInfo>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct CheckReport {
    pub ok: bool,
    pub protocol: u32,
    #[serde(deserialize_with = "null_as_default")]
    pub refs: Vec<RefCheck>,
    #[serde(deserialize_with = "null_as_default")]
    pub missing_clips: Vec<String>,
    #[serde(deserialize_with = "null_as_default")]
    pub unknown_items: Vec<String>,
    #[serde(deserialize_with = "null_as_default")]
    pub unknown_roles: Vec<String>,
}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct RefCheck {
    #[serde(deserialize_with = "null_as_default")]
    pub id: String,
    #[serde(deserialize_with = "null_as_default")]
    pub status: String,
    /// Absent (or null) when the room was skipped.
    #[serde(deserialize_with = "null_as_default")]
    pub resolved_type: String,
    pub coords: Option<crate::model::RoomCell>,
    pub candidates: usize,
}
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ImportReport {
    pub ok: bool,
    pub name: String,
    pub added_clips: Vec<String>,
    pub skipped_clips: Vec<String>,
    pub conflicts: Vec<String>,
    pub error: Option<String>,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum SaveError {
    Conflict(String),
    Other(String),
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Catalog {
    pub roles: Vec<String>,
    pub rooms: Vec<String>,
    pub doors: Vec<String>,
    pub items: Vec<String>,
    pub audio_files: Vec<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct SceneList {
    pub scenes: Vec<String>,
    pub active_lobby: Option<String>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Capture {
    pub ok: bool,
    pub error: Option<String>,
    /// The room the pose is relative to; empty when the viewer's room is not unique.
    pub room: String,
    pub current_room: String,
    pub room_unique: bool,
    pub anchor_resolved: bool,
    pub position: Vec3,
    pub rotation: Euler,
    /// An aimed capture hit the floor (else it is the viewer's own spot).
    pub aimed: bool,
    pub distance: f32,
    pub room_ref: Option<RoomRef>,
}

/// What a path recording collected.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Recording {
    pub ok: bool,
    pub error: Option<String>,
    /// The viewer moved, so the scene played and samples were taken.
    pub started: bool,
    pub samples: Vec<PathSample>,
    pub rooms: std::collections::HashMap<String, RoomRef>,
}

/// A clip's loudness over time, for drawing it on the timeline.
#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Waveform {
    pub ok: bool,
    pub error: Option<String>,
    pub duration: f32,
    pub points_per_second: u32,
    /// 0–255 per point.
    pub peaks: Vec<u8>,
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
struct SceneReply {
    ok: bool,
    error: Option<String>,
    scene: Option<Scene>,
    revision: Option<String>,
}

fn parse_save_reply(r: SceneReply) -> Result<String, SaveError> {
    if r.ok {
        Ok(r.revision.unwrap_or_default())
    } else if r.error.as_deref() == Some("conflict") {
        Err(SaveError::Conflict(r.revision.unwrap_or_default()))
    } else {
        Err(SaveError::Other(
            r.error.unwrap_or_else(|| "Save failed".into()),
        ))
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
struct ActionsReply {
    ok: bool,
    error: Option<String>,
    actions: Vec<String>,
}

fn enc(name: &str) -> String {
    let mut out = String::new();
    for b in name.bytes() {
        match b {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'~' => {
                out.push(b as char)
            }
            _ => out.push_str(&format!("%{b:02X}")),
        }
    }
    out
}

impl Api {
    pub fn new(base: &str, token: &str, token_file: &str) -> Self {
        let agent: ureq::Agent = ureq::Agent::config_builder()
            .http_status_as_error(false)
            .timeout_global(Some(Duration::from_secs(5)))
            .build()
            .into();
        Self {
            base: base.trim().trim_end_matches('/').to_string(),
            agent,
            token: Arc::new(Mutex::new(TokenConfig {
                override_token: token.to_string(),
                token_file: if token_file.is_empty() {
                    default_token_file()
                } else {
                    token_file.to_string()
                },
            })),
        }
    }

    pub fn base(&self) -> &str {
        &self.base
    }

    fn read<T: DeserializeOwned>(
        res: Result<ureq::http::Response<ureq::Body>, ureq::Error>,
    ) -> Result<T, String> {
        let mut res = res.map_err(|e| match e {
            ureq::Error::Io(io) if io.kind() == std::io::ErrorKind::ConnectionRefused => {
                "Bridge offline — run `slc cs studio start`".to_string()
            }
            ureq::Error::ConnectionFailed | ureq::Error::HostNotFound => {
                "Bridge offline — run `slc cs studio start`".to_string()
            }
            other => other.to_string(),
        })?;
        let status = res.status();
        res.body_mut()
            .with_config()
            .limit(64 * 1024 * 1024)
            .read_json::<T>()
            .map_err(|e| format!("HTTP {status}: {e}"))
    }

    fn get<T: DeserializeOwned>(&self, path: &str) -> Result<T, String> {
        let mut token = self.current_token();
        for attempt in 0..2 {
            let res = self
                .agent
                .get(format!("{}{path}", self.base))
                .header("X-Studio-Token", &token)
                .call();
            if res.as_ref().is_ok_and(|r| r.status().as_u16() == 401) {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            return Self::read(res);
        }
        Err(self.auth_message())
    }

    fn post<T: DeserializeOwned>(&self, path: &str, body: &impl Serialize) -> Result<T, String> {
        let encoded = serde_json::to_vec(body).map_err(|e| e.to_string())?;
        let mut token = self.current_token();
        for attempt in 0..2 {
            let res = self
                .agent
                .post(format!("{}{path}", self.base))
                .header("X-Studio-Token", &token)
                .send(&encoded);
            if res.as_ref().is_ok_and(|r| r.status().as_u16() == 401) {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            return Self::read(res);
        }
        Err(self.auth_message())
    }

    fn current_token(&self) -> String {
        let cfg = self.token.lock().expect("token mutex");
        resolve_token(&cfg.override_token, &cfg.token_file)
    }
    fn reread_token(&self) -> String {
        self.current_token()
    }

    pub fn status(&self) -> Result<Status, String> {
        self.get("/api/status")
    }

    pub fn catalog(&self) -> Result<Catalog, String> {
        self.get("/api/catalog")
    }

    pub fn scenes(&self) -> Result<SceneList, String> {
        self.get("/api/scenes")
    }

    pub fn load(&self, name: &str) -> Result<(Scene, String), String> {
        let r: SceneReply = self.get(&format!("/api/scenes/{}", enc(name)))?;
        match (r.ok, r.scene) {
            (true, Some(scene)) => Ok((scene, r.revision.unwrap_or_default())),
            _ => Err(r
                .error
                .unwrap_or_else(|| format!("Scene not found: {name}"))),
        }
    }

    pub fn save(
        &self,
        scene: &Scene,
        base_revision: Option<&str>,
        force: bool,
    ) -> Result<String, SaveError> {
        let body = json!({"scene":scene,"baseRevision":base_revision,"force":force});
        let r: SceneReply = self
            .post(&format!("/api/scenes/{}", enc(&scene.name)), &body)
            .map_err(SaveError::Other)?;
        parse_save_reply(r)
    }

    pub fn auth_message(&self) -> String {
        if self.current_token().is_empty() {
            "Auth failed — token file is empty or missing".into()
        } else {
            "Auth failed — check the Studio token".into()
        }
    }

    pub fn check(&self, scene: &Scene) -> Result<CheckReport, String> {
        self.post("/api/studio/check", &json!({"scene":scene}))
    }

    pub fn templates(&self) -> Result<Vec<String>, String> {
        #[derive(Default, Deserialize)]
        #[serde(default, rename_all = "camelCase")]
        struct R {
            templates: Vec<String>,
        }
        Ok(self.get::<R>("/api/templates")?.templates)
    }
    pub fn template(&self, name: &str) -> Result<Scene, String> {
        let r: SceneReply = self.get(&format!("/api/templates/{}", enc(name)))?;
        r.scene
            .ok_or_else(|| r.error.unwrap_or_else(|| "Template not found".into()))
    }
    pub fn save_template(&self, name: &str, scene: &Scene) -> Result<(), String> {
        self.post::<Reply>(
            &format!("/api/templates/{}", enc(name)),
            &json!({"scene":scene}),
        )?
        .into_result()
        .map(|_| ())
    }
    pub fn export(&self, name: &str) -> Result<Vec<u8>, String> {
        self.binary_get(&format!("/api/scenes/{}/export", enc(name)))
    }
    pub fn import(&self, name: &str, bytes: &[u8]) -> Result<ImportReport, String> {
        let mut token = self.current_token();
        for attempt in 0..2 {
            let mut res = self
                .agent
                .post(format!(
                    "{}/api/scenes/import?name={}",
                    self.base,
                    enc(name)
                ))
                .header("X-Studio-Token", &token)
                .header("Content-Type", "application/zip")
                .send(bytes)
                .map_err(|e| e.to_string())?;
            if res.status().as_u16() == 401 {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            return res.body_mut().read_json().map_err(|e| e.to_string());
        }
        Err(self.auth_message())
    }

    fn binary_get(&self, path: &str) -> Result<Vec<u8>, String> {
        let mut token = self.current_token();
        for attempt in 0..2 {
            let mut r = self
                .agent
                .get(format!("{}{path}", self.base))
                .header("X-Studio-Token", &token)
                .call()
                .map_err(|e| e.to_string())?;
            if r.status().as_u16() == 401 {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            return r
                .body_mut()
                .with_config()
                .limit(64 * 1024 * 1024)
                .read_to_vec()
                .map_err(|e| e.to_string());
        }
        Err(self.auth_message())
    }

    /// Renames a saved scene on the bridge (the lobby setting follows). Returns the new file's revision.
    pub fn rename(&self, old: &str, new: &str) -> Result<String, String> {
        let r: RenameReply = self.post(
            &format!("/api/scenes/{}/rename", enc(old)),
            &json!({ "newName": new }),
        )?;
        if r.ok {
            Ok(r.revision)
        } else {
            Err(r.error.unwrap_or_else(|| "Rename failed".into()))
        }
    }

    pub fn delete(&self, name: &str) -> Result<(), String> {
        let mut token = self.current_token();
        for attempt in 0..2 {
            let res = self
                .agent
                .delete(format!("{}/api/scenes/{}", self.base, enc(name)))
                .header("X-Studio-Token", &token)
                .call();
            if res.as_ref().is_ok_and(|r| r.status().as_u16() == 401) {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            let r: Reply = Self::read(res)?;
            return r.into_result().map(|_| ());
        }
        Err(self.auth_message())
    }

    pub fn set_lobby(&self, name: &str) -> Result<String, String> {
        let mut token = self.current_token();
        for attempt in 0..2 {
            let res = self
                .agent
                .post(format!("{}/api/scenes/{}/set-lobby", self.base, enc(name)))
                .header("X-Studio-Token", &token)
                .send_empty();
            if res.as_ref().is_ok_and(|r| r.status().as_u16() == 401) {
                if attempt == 0 {
                    token = self.reread_token();
                    continue;
                }
                return Err(self.auth_message());
            }
            let r: Reply = Self::read(res)?;
            return r.into_result();
        }
        Err(self.auth_message())
    }

    pub fn set_target(&self, player_id: i32) -> Result<(), String> {
        self.post::<Reply>("/api/studio/target", &json!({ "playerId": player_id }))?
            .into_result()
            .map(|_| ())
    }

    /// The viewer's pose; `aim`: where a person would stand on the floor the viewer looks at,
    /// facing the viewer (for placing actors).
    pub fn capture(&self, anchor_room: &str, aim: bool) -> Result<Capture, String> {
        let c: Capture = self.post(
            "/api/studio/capture",
            &json!({ "anchorRoom": anchor_room, "aim": aim }),
        )?;
        if c.ok {
            Ok(c)
        } else {
            Err(c.error.clone().unwrap_or_else(|| "Capture failed".into()))
        }
    }

    pub fn teleport(
        &self,
        anchor_room: &str,
        room: &str,
        room_ref: Option<&RoomRef>,
        position: Vec3,
        rotation: Euler,
    ) -> Result<(), String> {
        self.post::<Reply>(
            "/api/studio/teleport",
            &json!({ "anchorRoom": anchor_room, "room": room, "roomRef": room_ref, "position": position, "rotation": rotation }),
        )?
        .into_result()
        .map(|_| ())
    }

    pub fn scrub(&self, scene: &Scene, time: f32, apply_camera: bool) -> Result<(), String> {
        self.post::<Reply>(
            "/api/studio/scrub",
            &json!({ "scene": scene, "time": time, "applyCamera": apply_camera }),
        )?
        .into_result()
        .map(|_| ())
    }

    /// Moves the playhead of the preview the bridge already has. `Ok(false)`: it has none, send a
    /// full [`Api::scrub`] instead.
    pub fn seek(&self, time: f32, apply_camera: bool) -> Result<bool, String> {
        let r: Reply = self.post(
            "/api/studio/seek",
            &json!({ "time": time, "applyCamera": apply_camera }),
        )?;
        match r.into_result() {
            Ok(_) => Ok(true),
            Err(e) if e == "no-session" => Ok(false),
            Err(e) => Err(e),
        }
    }

    pub fn waveform(&self, clip: &str, points_per_second: u32) -> Result<Waveform, String> {
        let w: Waveform = self.post(
            "/api/studio/waveform",
            &json!({ "clip": clip, "pointsPerSecond": points_per_second }),
        )?;
        if w.ok {
            Ok(w)
        } else {
            Err(w.error.clone().unwrap_or_else(|| "No waveform".into()))
        }
    }

    pub fn play(&self, scene: &Scene, from: f32, apply_camera: bool) -> Result<(), String> {
        self.post::<Reply>(
            "/api/studio/play",
            &json!({ "scene": scene, "fromTime": from, "applyCamera": apply_camera, "lockCamera": apply_camera }),
        )?
        .into_result()
        .map(|_| ())
    }

    pub fn pause(&self) -> Result<(), String> {
        self.post::<Reply>("/api/studio/pause", &json!({}))?
            .into_result()
            .map(|_| ())
    }

    pub fn stop(&self) -> Result<(), String> {
        self.post::<Reply>("/api/studio/stop", &json!({}))?
            .into_result()
            .map(|_| ())
    }

    /// Arms a path recording for `actor_id`: the scene plays from `from` once the viewer moves.
    pub fn record_start(&self, scene: &Scene, actor_id: &str, from: f32) -> Result<(), String> {
        self.post::<Reply>(
            "/api/studio/record/start",
            &json!({ "scene": scene, "actorId": actor_id, "fromTime": from }),
        )?
        .into_result()
        .map(|_| ())
    }

    pub fn record_stop(&self) -> Result<Recording, String> {
        let r: Recording = self.post("/api/studio/record/stop", &json!({}))?;
        if r.ok {
            Ok(r)
        } else {
            Err(r.error.unwrap_or_else(|| "Recording failed".into()))
        }
    }

    pub fn actor_actions(&self, actor_id: &str) -> Result<Vec<String>, String> {
        let r: ActionsReply =
            self.post("/api/studio/actor-actions", &json!({ "actorId": actor_id }))?;
        if r.ok {
            Ok(r.actions)
        } else {
            Err(r.error.unwrap_or_else(|| "No actions".into()))
        }
    }

    pub fn fire_action(&self, actor_id: &str, path: &str) -> Result<String, String> {
        self.post::<Reply>(
            "/api/studio/fire-action",
            &json!({ "actorId": actor_id, "path": path }),
        )?
        .into_result()
    }

    pub fn test_event(&self, scene: &Scene, event: &GameEvent) -> Result<String, String> {
        self.post::<Reply>(
            "/api/studio/test-event",
            &json!({ "scene": scene, "event": event }),
        )?
        .into_result()
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn encodes_scene_names() {
        assert_eq!(super::enc("Lobby_01"), "Lobby_01");
        assert_eq!(super::enc("a b/c"), "a%20b%2Fc");
    }

    #[test]
    fn manual_token_overrides_token_file_and_file_is_trimmed() {
        let path = std::env::temp_dir().join(format!("studio-token-test-{}", std::process::id()));
        std::fs::write(&path, " file-token \n").unwrap();
        assert_eq!(
            super::resolve_token("manual-token", path.to_str().unwrap()),
            "manual-token"
        );
        assert_eq!(
            super::resolve_token("", path.to_str().unwrap()),
            "file-token"
        );
        let _ = std::fs::remove_file(path);
    }

    #[test]
    fn parses_conflict_revision_from_save_reply() {
        let reply: super::SceneReply =
            serde_json::from_str(r#"{"ok":false,"error":"conflict","revision":"abc123"}"#).unwrap();
        assert_eq!(
            super::parse_save_reply(reply),
            Err(super::SaveError::Conflict("abc123".into()))
        );
    }
}

#[derive(Clone, Debug, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
struct RenameReply {
    ok: bool,
    error: Option<String>,
    revision: String,
}

/// Reads `null` as the type's default (the bridge may send null for missing values).
fn null_as_default<'de, D, T>(d: D) -> Result<T, D::Error>
where
    D: serde::Deserializer<'de>,
    T: Default + Deserialize<'de>,
{
    Ok(Option::<T>::deserialize(d)?.unwrap_or_default())
}

#[cfg(test)]
mod check_tests {
    #[test]
    fn check_report_accepts_nulls() {
        let json = r#"{"ok":true,"protocol":3,"refs":[{"id":"r3","status":"skipped","resolvedType":null,"coords":null,"candidates":0}],"missingClips":null}"#;
        let r: super::CheckReport = serde_json::from_str(json).unwrap();
        assert_eq!(r.refs[0].status, "skipped");
        assert!(r.refs[0].resolved_type.is_empty() && r.refs[0].coords.is_none() && r.missing_clips.is_empty());
    }
}
