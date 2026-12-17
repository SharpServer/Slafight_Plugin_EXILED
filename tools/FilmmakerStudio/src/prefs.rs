//! Per-user window preferences, `~/.config/slafight-filmmaker-studio/settings.json`.

use std::path::PathBuf;

use meow_ui::theme::ThemeChoice;
use serde::{Deserialize, Serialize};

use crate::api::DEFAULT_SERVER;

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(default)]
pub struct Prefs {
    pub server: String,
    pub theme: ThemeChoice,
    pub pinned: bool,
    pub sidebar: bool,
    /// Pixels per second on the timeline.
    pub zoom: f32,
    pub snap: bool,
    /// Grid for snapping, in seconds.
    pub snap_step: f32,
    /// Push every edit and playhead move to the game.
    pub live: bool,
    /// Drive the viewer's camera from the camera track while scrubbing (off = fly freely).
    pub cam_preview: bool,
    /// Allow in-game keybinds (K / G / Y / MiddleClick / ← → / V) to drive Studio without Alt-Tab.
    pub remote_control: bool,
    /// Seconds to auto-advance the playhead after capturing a key from in-game (0 = stay).
    pub auto_step: f32,
    pub viewport: bool,
    /// Rule-of-thirds guides over the viewport.
    pub grid: bool,
    /// Height of the timeline area under the viewport.
    pub timeline_h: f32,
    pub last_scene: Option<String>,
}

impl Default for Prefs {
    fn default() -> Self {
        Self {
            server: DEFAULT_SERVER.into(),
            theme: ThemeChoice::System,
            pinned: false,
            sidebar: true,
            zoom: 80.,
            snap: true,
            snap_step: 0.1,
            live: true,
            cam_preview: true,
            remote_control: true,
            auto_step: 1.0,
            viewport: true,
            grid: false,
            timeline_h: 300.,
            last_scene: None,
        }
    }
}

fn path() -> Option<PathBuf> {
    Some(
        dirs::config_dir()?
            .join("slafight-filmmaker-studio")
            .join("settings.json"),
    )
}

impl Prefs {
    pub fn load() -> Self {
        path()
            .and_then(|p| std::fs::read_to_string(p).ok())
            .and_then(|s| serde_json::from_str(&s).ok())
            .unwrap_or_default()
    }

    pub fn save(&self) {
        let Some(p) = path() else { return };
        if let Some(dir) = p.parent() {
            let _ = std::fs::create_dir_all(dir);
        }
        if let Ok(json) = serde_json::to_string_pretty(self) {
            let tmp = p.with_extension("json.tmp");
            if std::fs::write(&tmp, json).is_ok() {
                let _ = std::fs::rename(tmp, p);
            }
        }
    }
}
