//! Snapshot undo / redo for the open scene.

use std::time::{Duration, Instant};

use crate::model::Scene;

const LIMIT: usize = 200;
/// Edits with the same tag inside this window (typing in one field) are one undo step.
const MERGE: Duration = Duration::from_millis(1500);

#[derive(Default)]
pub struct History {
    undo: Vec<Scene>,
    redo: Vec<Scene>,
    last: Option<(String, Instant)>,
}

impl History {
    pub fn clear(&mut self) {
        self.undo.clear();
        self.redo.clear();
        self.last = None;
    }

    /// Call with the scene as it was *before* an edit. `tag` merges repeated edits of one field.
    pub fn record(&mut self, before: &Scene, tag: Option<&str>) {
        let now = Instant::now();
        if let (Some(tag), Some((last, at))) = (tag, &self.last)
            && last == tag
            && now.duration_since(*at) < MERGE
        {
            self.last = Some((tag.to_string(), now));
            return;
        }
        self.undo.push(before.clone());
        if self.undo.len() > LIMIT {
            self.undo.remove(0);
        }
        self.redo.clear();
        self.last = tag.map(|t| (t.to_string(), now));
    }

    pub fn undo(&mut self, current: &Scene) -> Option<Scene> {
        let prev = self.undo.pop()?;
        self.redo.push(current.clone());
        self.last = None;
        Some(prev)
    }

    pub fn redo(&mut self, current: &Scene) -> Option<Scene> {
        let next = self.redo.pop()?;
        self.undo.push(current.clone());
        self.last = None;
        Some(next)
    }

    pub fn can_undo(&self) -> bool {
        !self.undo.is_empty()
    }

    pub fn can_redo(&self) -> bool {
        !self.redo.is_empty()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn merges_typing_and_redoes() {
        let mut h = History::default();
        let a = Scene::new("a");
        let mut b = a.clone();
        b.duration = 20.;
        h.record(&a, Some("dur"));
        h.record(&b, Some("dur"));
        assert_eq!(h.undo.len(), 1);
        let mut c = b.clone();
        c.duration = 30.;
        let back = h.undo(&c).unwrap();
        assert_eq!(back.duration, 15.);
        assert_eq!(h.redo(&back).unwrap().duration, 30.);
    }
}
