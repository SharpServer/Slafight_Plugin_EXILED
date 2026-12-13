//! What is selected on the timeline, and the edits every selectable item supports.

use crate::model::{Scene, short_id};

#[derive(Clone, Debug, Default, PartialEq, Eq, Hash)]
pub enum Sel {
    /// Nothing: the inspector shows the scene settings.
    #[default]
    None,
    CameraKey(u64),
    Actor(String),
    ActorKey(String, u64),
    ActorAction(String, u64),
    Light(String),
    LightKey(String, u64),
    Event(u64),
    Audio(u64),
    RoomLight(u64),
    Marker(u64),
}

impl Sel {
    /// A timed item (draggable on the timeline), as opposed to a track or nothing.
    pub fn is_item(&self) -> bool {
        !matches!(self, Sel::None | Sel::Actor(_) | Sel::Light(_))
    }

    pub fn title(&self) -> &'static str {
        match self {
            Sel::None => "Scene",
            Sel::CameraKey(_) => "Camera key",
            Sel::Actor(_) => "Actor",
            Sel::ActorKey(..) => "Actor pose",
            Sel::ActorAction(..) => "Action pin",
            Sel::Light(_) => "Light",
            Sel::LightKey(..) => "Light key",
            Sel::Event(_) => "Game event",
            Sel::Audio(_) => "Audio cue",
            Sel::RoomLight(_) => "Room lights",
            Sel::Marker(_) => "Marker",
        }
    }

    pub fn exists(&self, s: &Scene) -> bool {
        match self {
            Sel::None => true,
            Sel::Actor(id) => s.actor(id).is_some(),
            Sel::Light(id) => s.light(id).is_some(),
            _ => self.time(s).is_some(),
        }
    }

    pub fn time(&self, s: &Scene) -> Option<f32> {
        match self {
            Sel::CameraKey(u) => s.camera_keys.iter().find(|k| k.uid == *u).map(|k| k.time),
            Sel::ActorKey(a, u) => s
                .actor(a)?
                .keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| k.time),
            Sel::ActorAction(a, u) => s
                .actor(a)?
                .actions
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| k.time),
            Sel::LightKey(l, u) => s
                .light(l)?
                .keys
                .iter()
                .find(|k| k.uid == *u)
                .map(|k| k.time),
            Sel::Event(u) => s.events.iter().find(|k| k.uid == *u).map(|k| k.time),
            Sel::Audio(u) => s.audio.iter().find(|k| k.uid == *u).map(|k| k.time),
            Sel::RoomLight(u) => s.room_lights.iter().find(|k| k.uid == *u).map(|k| k.time),
            Sel::Marker(u) => s.markers.iter().find(|k| k.uid == *u).map(|k| k.time),
            Sel::None | Sel::Actor(_) | Sel::Light(_) => None,
        }
    }

    /// Moves the item to `t` (an audio cue keeps its length). Call `normalize` afterwards.
    pub fn set_time(&self, s: &mut Scene, t: f32) -> bool {
        let t = t.max(0.);
        match self {
            Sel::CameraKey(u) => s
                .camera_keys
                .iter_mut()
                .find(|k| k.uid == *u)
                .map(|k| k.time = t)
                .is_some(),
            Sel::ActorKey(a, u) => s
                .actor_mut(a)
                .and_then(|a| a.keys.iter_mut().find(|k| k.uid == *u))
                .map(|k| k.time = t)
                .is_some(),
            Sel::ActorAction(a, u) => s
                .actor_mut(a)
                .and_then(|a| a.actions.iter_mut().find(|k| k.uid == *u))
                .map(|k| k.time = t)
                .is_some(),
            Sel::LightKey(l, u) => s
                .light_mut(l)
                .and_then(|l| l.keys.iter_mut().find(|k| k.uid == *u))
                .map(|k| k.time = t)
                .is_some(),
            Sel::Event(u) => s
                .events
                .iter_mut()
                .find(|k| k.uid == *u)
                .map(|k| k.time = t)
                .is_some(),
            Sel::Audio(u) => s
                .audio
                .iter_mut()
                .find(|k| k.uid == *u)
                .map(|k| {
                    if let Some(stop) = k.stop_at.as_mut() {
                        *stop = (*stop + t - k.time).max(t);
                    }
                    k.time = t;
                })
                .is_some(),
            Sel::RoomLight(u) => s
                .room_lights
                .iter_mut()
                .find(|k| k.uid == *u)
                .map(|k| k.time = t)
                .is_some(),
            Sel::Marker(u) => s
                .markers
                .iter_mut()
                .find(|k| k.uid == *u)
                .map(|k| k.time = t)
                .is_some(),
            Sel::None | Sel::Actor(_) | Sel::Light(_) => false,
        }
    }

    /// Removes the item or track. Returns whether anything was removed.
    pub fn delete(&self, s: &mut Scene) -> bool {
        fn take<T>(v: &mut Vec<T>, keep: impl Fn(&T) -> bool) -> bool {
            let n = v.len();
            v.retain(keep);
            v.len() != n
        }
        match self {
            Sel::None => false,
            Sel::CameraKey(u) => take(&mut s.camera_keys, |k| k.uid != *u),
            Sel::Actor(id) => {
                let removed = take(&mut s.actors, |a| a.id != *id);
                for a in &mut s.audio {
                    if a.attach_actor_id == *id {
                        a.attach_actor_id.clear();
                    }
                }
                removed
            }
            Sel::ActorKey(a, u) => s
                .actor_mut(a)
                .is_some_and(|a| take(&mut a.keys, |k| k.uid != *u)),
            Sel::ActorAction(a, u) => s
                .actor_mut(a)
                .is_some_and(|a| take(&mut a.actions, |k| k.uid != *u)),
            Sel::Light(id) => take(&mut s.lights, |l| l.id != *id),
            Sel::LightKey(l, u) => s
                .light_mut(l)
                .is_some_and(|l| take(&mut l.keys, |k| k.uid != *u)),
            Sel::Event(u) => take(&mut s.events, |k| k.uid != *u),
            Sel::Audio(u) => take(&mut s.audio, |k| k.uid != *u),
            Sel::RoomLight(u) => take(&mut s.room_lights, |k| k.uid != *u),
            Sel::Marker(u) => take(&mut s.markers, |k| k.uid != *u),
        }
    }

    /// Copies the item to time `t` and returns the copy's selection. Uids are assigned here so
    /// the copy can be selected before `normalize`.
    pub fn duplicate_at(&self, s: &mut Scene, t: f32) -> Option<Sel> {
        use crate::model::next_uid;
        let uid = next_uid();
        match self {
            Sel::CameraKey(u) => {
                let mut k = s.camera_keys.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time) = (uid, t);
                s.camera_keys.push(k);
                Some(Sel::CameraKey(uid))
            }
            Sel::ActorKey(a, u) => {
                let actor = s.actor_mut(a)?;
                let mut k = actor.keys.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time) = (uid, t);
                actor.keys.push(k);
                Some(Sel::ActorKey(a.clone(), uid))
            }
            Sel::ActorAction(a, u) => {
                let actor = s.actor_mut(a)?;
                let mut k = actor.actions.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time) = (uid, t);
                actor.actions.push(k);
                Some(Sel::ActorAction(a.clone(), uid))
            }
            Sel::LightKey(l, u) => {
                let light = s.light_mut(l)?;
                let mut k = light.keys.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time) = (uid, t);
                light.keys.push(k);
                Some(Sel::LightKey(l.clone(), uid))
            }
            Sel::Event(u) => {
                let mut k = s.events.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time, k.id) = (uid, t, short_id());
                s.events.push(k);
                Some(Sel::Event(uid))
            }
            Sel::Audio(u) => {
                let mut k = s.audio.iter().find(|k| k.uid == *u)?.clone();
                k.stop_at = k.stop_at.map(|stop| stop - k.time + t);
                (k.uid, k.time, k.id) = (uid, t, short_id());
                s.audio.push(k);
                Some(Sel::Audio(uid))
            }
            Sel::RoomLight(u) => {
                let mut k = s.room_lights.iter().find(|k| k.uid == *u)?.clone();
                (k.uid, k.time, k.id) = (uid, t, short_id());
                s.room_lights.push(k);
                Some(Sel::RoomLight(uid))
            }
            Sel::Actor(id) => {
                let mut a = s.actor(id)?.clone();
                a.id = short_id();
                a.name = format!("{} copy", a.name);
                a.keys.iter_mut().for_each(|k| k.uid = next_uid());
                a.actions.iter_mut().for_each(|k| k.uid = next_uid());
                let sel = Sel::Actor(a.id.clone());
                s.actors.push(a);
                Some(sel)
            }
            Sel::Light(id) => {
                let mut l = s.light(id)?.clone();
                l.id = short_id();
                l.name = format!("{} copy", l.name);
                l.keys.iter_mut().for_each(|k| k.uid = next_uid());
                let sel = Sel::Light(l.id.clone());
                s.lights.push(l);
                Some(sel)
            }
            Sel::Marker(_) | Sel::None => None,
        }
    }

    /// The track an item belongs to, for highlighting its header.
    pub fn track_id(&self) -> Option<&str> {
        match self {
            Sel::Actor(a) | Sel::ActorKey(a, _) | Sel::ActorAction(a, _) => Some(a),
            Sel::Light(l) | Sel::LightKey(l, _) => Some(l),
            _ => None,
        }
    }
}

/// All timed lane items, in display order. Ruler markers are intentionally separate.
pub fn timeline_items(s: &Scene) -> Vec<Sel> {
    let mut v: Vec<Sel> = s
        .camera_keys
        .iter()
        .map(|k| Sel::CameraKey(k.uid))
        .collect();
    for a in &s.actors {
        v.extend(a.keys.iter().map(|k| Sel::ActorKey(a.id.clone(), k.uid)));
        v.extend(
            a.actions
                .iter()
                .map(|k| Sel::ActorAction(a.id.clone(), k.uid)),
        );
    }
    for l in &s.lights {
        v.extend(l.keys.iter().map(|k| Sel::LightKey(l.id.clone(), k.uid)));
    }
    v.extend(s.events.iter().map(|k| Sel::Event(k.uid)));
    v.extend(s.audio.iter().map(|k| Sel::Audio(k.uid)));
    v.extend(s.room_lights.iter().map(|k| Sel::RoomLight(k.uid)));
    v
}

pub fn move_group(s: &mut Scene, items: &[Sel], delta: f32) -> f32 {
    let earliest = items
        .iter()
        .filter_map(|i| i.time(s))
        .fold(f32::INFINITY, f32::min);
    if !earliest.is_finite() {
        return 0.;
    }
    let delta = delta.max(-earliest);
    for i in items {
        if let Some(t) = i.time(s) {
            i.set_time(s, t + delta);
        }
    }
    delta
}

/// Insert or remove a span. Cues move as a unit, including audio stop times.
pub fn change_time(s: &mut Scene, at: f32, amount: f32, remove: bool) -> usize {
    let items: Vec<_> = timeline_items(s)
        .into_iter()
        .chain(s.markers.iter().map(|m| Sel::Marker(m.uid)))
        .collect();
    let mut deleted = 0;
    for item in items {
        if let Some(t) = item.time(s) {
            if remove && t >= at && t < at + amount {
                item.delete(s);
                deleted += 1;
            } else if t >= if remove { at + amount } else { at } {
                item.set_time(s, t + if remove { -amount } else { amount });
            }
        }
    }
    s.duration = if remove {
        s.duration - amount
    } else {
        s.duration + amount
    };
    s.normalize();
    deleted
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::model::{AudioCue, TransformKey};

    #[test]
    fn moves_duplicates_and_deletes_by_uid() {
        let mut s = Scene::new("t");
        s.camera_keys.push(TransformKey {
            time: 1.,
            ..Default::default()
        });
        s.audio.push(AudioCue {
            time: 2.,
            stop_at: Some(5.),
            ..Default::default()
        });
        s.normalize();
        let cam = Sel::CameraKey(s.camera_keys[0].uid);
        let aud = Sel::Audio(s.audio[0].uid);

        assert!(aud.set_time(&mut s, 4.));
        assert_eq!(s.audio[0].stop_at, Some(7.));

        let copy = cam.duplicate_at(&mut s, 0.5).unwrap();
        s.normalize();
        assert_eq!(copy.time(&s), Some(0.5));
        assert_eq!(
            cam.time(&s),
            Some(1.),
            "the original keeps its uid after re-sorting"
        );

        assert!(cam.delete(&mut s));
        assert!(!cam.exists(&s));
        assert!(copy.exists(&s));
    }
}

/// A private clipboard retains source track identities across scene switches.
#[derive(Clone)]
pub struct Clipboard {
    scene: Scene,
    items: Vec<Sel>,
    earliest: f32,
}
impl Clipboard {
    pub fn copy(scene: &Scene, items: &[Sel]) -> Option<Self> {
        let items: Vec<_> = items
            .iter()
            .filter(|s| s.is_item() && !matches!(s, Sel::Marker(_)) && s.exists(scene))
            .cloned()
            .collect();
        let earliest = items
            .iter()
            .filter_map(|s| s.time(scene))
            .fold(f32::INFINITY, f32::min);
        earliest.is_finite().then(|| Self {
            scene: scene.clone(),
            items,
            earliest,
        })
    }
    pub fn paste(&self, target: &mut Scene, at: f32) -> (Vec<Sel>, usize) {
        let mut result = Vec::new();
        let mut skipped = 0;
        for item in &self.items {
            let mut source = self.scene.clone();
            let Some(copy) = item.duplicate_at(
                &mut source,
                at + item.time(&self.scene).unwrap_or(self.earliest) - self.earliest,
            ) else {
                continue;
            };
            macro_rules! transfer {
                ($field:ident, $uid:expr) => {{
                    if let Some(index) = source.$field.iter().position(|x| x.uid == $uid) {
                        target.$field.push(source.$field.remove(index));
                        true
                    } else {
                        false
                    }
                }};
            }
            let ok = match &copy {
                Sel::CameraKey(u) => transfer!(camera_keys, *u),
                Sel::Event(u) => transfer!(events, *u),
                Sel::Audio(u) => transfer!(audio, *u),
                Sel::RoomLight(u) => transfer!(room_lights, *u),
                Sel::ActorKey(id, u) => match (source.actor_mut(id), target.actor_mut(id)) {
                    (Some(a), Some(b)) => {
                        if let Some(i) = a.keys.iter().position(|x| x.uid == *u) {
                            b.keys.push(a.keys.remove(i));
                            true
                        } else {
                            false
                        }
                    }
                    _ => false,
                },
                Sel::ActorAction(id, u) => match (source.actor_mut(id), target.actor_mut(id)) {
                    (Some(a), Some(b)) => {
                        if let Some(i) = a.actions.iter().position(|x| x.uid == *u) {
                            b.actions.push(a.actions.remove(i));
                            true
                        } else {
                            false
                        }
                    }
                    _ => false,
                },
                Sel::LightKey(id, u) => match (source.light_mut(id), target.light_mut(id)) {
                    (Some(a), Some(b)) => {
                        if let Some(i) = a.keys.iter().position(|x| x.uid == *u) {
                            b.keys.push(a.keys.remove(i));
                            true
                        } else {
                            false
                        }
                    }
                    _ => false,
                },
                _ => false,
            };
            if ok {
                result.push(copy);
            } else {
                skipped += 1;
            }
        }
        (result, skipped)
    }
}

#[cfg(test)]
mod batch_tests {
    use super::*;
    use crate::model::{Actor, AudioCue, Marker, TransformKey};

    #[test]
    fn group_move_clamps_and_duplicate_preserves_offsets() {
        let mut s = Scene::new("test");
        s.camera_keys = vec![
            TransformKey {
                time: 1.,
                ..Default::default()
            },
            TransformKey {
                time: 3.,
                ..Default::default()
            },
        ];
        s.normalize();
        let items = timeline_items(&s);
        assert_eq!(move_group(&mut s, &items, -5.), -1.);
        let clip = Clipboard::copy(&s, &items).unwrap();
        let (copies, skipped) = clip.paste(&mut s, 4.);
        assert_eq!(skipped, 0);
        let mut times: Vec<_> = copies.iter().filter_map(|i| i.time(&s)).collect();
        times.sort_by(f32::total_cmp);
        assert_eq!(times, [4., 6.]);
    }

    #[test]
    fn clipboard_maps_tracks_and_skips_missing() {
        let mut src = Scene::new("source");
        src.actors.push(Actor {
            id: "actor".into(),
            keys: vec![TransformKey {
                time: 2.,
                ..Default::default()
            }],
            ..Default::default()
        });
        src.audio.push(AudioCue {
            time: 3.,
            stop_at: Some(5.),
            ..Default::default()
        });
        src.normalize();
        let clip = Clipboard::copy(&src, &timeline_items(&src)).unwrap();
        let mut dst = Scene::new("target");
        let (items, skipped) = clip.paste(&mut dst, 10.);
        assert_eq!((items.len(), skipped), (1, 1));
        assert_eq!((dst.audio[0].time, dst.audio[0].stop_at), (11., Some(13.)));
        dst.actors.push(Actor {
            id: "actor".into(),
            ..Default::default()
        });
        assert_eq!(clip.paste(&mut dst, 10.).0.len(), 2);
        assert_eq!(dst.actors[0].keys[0].time, 10.);
    }

    #[test]
    fn insert_remove_time_and_markers() {
        let mut s = Scene::new("time");
        s.camera_keys = vec![
            TransformKey {
                time: 2.,
                ..Default::default()
            },
            TransformKey {
                time: 4.,
                ..Default::default()
            },
        ];
        s.audio.push(AudioCue {
            time: 5.,
            stop_at: Some(8.),
            ..Default::default()
        });
        s.markers.push(Marker {
            time: -1.,
            label: "start".into(),
            ..Default::default()
        });
        s.normalize();
        assert_eq!(s.markers[0].time, 0.);
        assert_ne!(s.markers[0].uid, 0);
        assert!(s.item_times().contains(&0.));
        change_time(&mut s, 3., 2., false);
        assert_eq!((s.audio[0].time, s.audio[0].stop_at), (7., Some(10.)));
        assert_eq!(change_time(&mut s, 2., 4., true), 1);
        assert_eq!(s.camera_keys[0].time, 2.);
        assert_eq!((s.audio[0].time, s.audio[0].stop_at), (3., Some(6.)));
    }
}
