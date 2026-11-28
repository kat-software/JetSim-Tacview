# In-game playback plan

Players stand around a table with a scaled-down 3D map of the world and watch a recording play back on it: small aircraft fly the recorded paths, tracers fly again, kills show up on a timeline. Controls work like ProTV's: anyone can use them until someone with permission locks them.

This is the plan, not the build. Things to check before building on them are under "To verify".

## Decisions

| Question | Answer |
|---|---|
| Where | On a table, as a scaled-down 3D map |
| Models | The world creator supplies the map and a simplified model per aircraft type |
| Who controls | Like ProTV's lock: unlocked, anyone can; locked, only the instance owner, the master and an allow list |
| Older recordings | Saved in a compact format to persistence, or loaded from a VRCUrl |

## What we already have

The recorder holds everything a replay needs, in arrays in memory:

| Data | Where | Per entry |
|---|---|---|
| Frame times | `_frameTimes` | about 4 per second |
| Positions, rotations, speeds | `_positions`, `_rotations`, `_speeds` | one per vehicle per frame, origin offset already removed |
| Vehicle info | `_vehicleNames`, `_vehicleCallsigns`, … | once per recording |
| Bullets | each `TV_BulletSource` | spawn and death time, sampled position and velocity, gravity scale |
| Hits | each `TV_BulletSource` | time, position, radius |
| Events | `_eventTimes`, `_eventKinds`, … | pilot, destroyed, take-off, landing, left, returned |

Positions are true world positions, so floating origin shifts don't matter on the table.

## Everyone needs the recording

A synced replay only syncs the clock, never the recording; that's far too big. So every player at the table needs their own copy:

- **Live sessions:** the recording's start and stop become synced events, so every player in the instance records the same session on their own client. Each copy is that client's view of the networked aircraft, which is close enough for a table replay.
- **Late joiners and older sessions:** load the recording from persistence or a VRCUrl (see "Older recordings").
- If a player has no copy, the table says so instead of showing an empty map.

## Components (Runtime, flight-system agnostic)

- **`TV_Table`:** the map. A root transform, the world point at the table's centre, and the scale, such as 1:2000. It turns a world position into a table position: `mapRoot.TransformPoint((worldPosition - worldCentre) / scale)`. Anything outside the map's bounds is hidden.
- **`TV_Player`:** the replay clock and the reading of the recording. One `Update` moves every model, and it turns itself off while paused.
- **`TV_PlaybackControls`:** play, pause, scrub, speed (0.25× to 8×), and the lock. It syncs the clock state.
- **Models:** `TV_VehicleRecorder` gets a `tableModel` prefab field, filled in by the world creator. `TV_Player` keeps a pool of them per recording, with a callsign label above each.

## Moving the models

Recordings are 4 frames a second, so models are interpolated between frames:

- **Frame pair:** step on from the last pair instead of searching, which is at most one step per frame while playing. Scrubbing does one binary search.
- **Position:** cubic Hermite between the two frames, with tangents from the neighbouring frames. A straight line would cut the corner of every turn: a jet at 250 m/s covers about 60 m between frames, which is noticeable even on a table.
- **Rotation:** `Quaternion.Slerp`, one extern call, then rotate by the table's rotation.
- **Cost:** about 15 to 20 Udon operations per aircraft per frame. I'll benchmark 16 aircraft in the batch project before building the controls.

## Tracers

Bullets fly in a straight line plus gravity, so a replay doesn't need to move them in Udon:

- A replay particle system simulates in the table's space. Each bullet is emitted with `ParticleSystem.Emit(EmitParams)` at its scaled spawn position, with its velocity divided by the scale and its lifetime from spawn to death.
- Gravity is in world units, so the replay system's gravity modifier is the bullet's gravity scale divided by the table scale. Then the arcs match.
- Bullets are emitted as the clock passes their spawn times, from a pointer into the sorted spawn list. Scrubbing back clears the system and re-emits the bullets alive at the new time.
- At 1:2000 a tracer moves about half a metre a second, which reads well on a table.

## Events

- **Destroyed:** a small burst on the model, and a kill-feed line naming the killer.
- **Left and returned:** hide and show the model.
- **Pilot:** update the label.
- **Take-off and landing:** timeline marks only.
- Kills get ticks on the timeline, so you can jump to them.

## Controls and the lock

Modelled on ProTV's controls lock:

- **Unlocked:** anyone can use the controls. Using one takes ownership of `TV_PlaybackControls`, then syncs the new state.
- **Locked:** only the instance owner, the master and an allow list set by the world creator can use them, or unlock them. Everyone else's buttons are greyed out.
- **Synced state:** playing or paused, speed, the lock, and the recording time at a network timestamp. Each client works out the current time from that, so there's no stream of updates.
- **Which recording:** the controls also sync which recording is shown (the live session or a loaded one), so everyone looks at the same one.

## Older recordings

### Compact format

The export text averages about 8 bytes per number, which is far too big for persistence. A compact binary format, base64 encoded wherever a string is needed:

- **Per aircraft per frame:** position as three 24-bit integers in decimetres (±838 km), rotation in smallest-three form (4 bytes), speed in 1 m/s steps (1 byte). That's about 14 bytes, against about 60 as text.
- **Times:** one start time and a fixed frame interval, with a byte per frame for drift.
- **Bullets:** keep every Nth one, quantized like the aircraft. Hits and events go in as they are.
- **Size:** a 10-minute, 4-aircraft recording at 4 frames a second is about 135 KB. At 2 frames a second, it's about 68 KB.

### Persistence

The world keeps the last few recordings in player data, so you can review a session after rejoining. Each player can only save their own player data, so whoever recorded the session saves it.

### VRCUrl

A recording hosted somewhere VRChat can load text from. The converter can write the compact format next to each `.acmi` file, ready to upload. Parsing runs in slices over several frames, like the export.

## To verify before building on it

1. **Persistence:** the size limit per player, and whether `PlayerData` stores bytes or only strings. The compact format's frame rate depends on this.
2. **String loading:** which domains `VRCStringDownloader` allows, how often it can be called, and whether players have to paste URLs into a `VRCUrlInputField`.
3. **Decoding in Udon:** what `Convert.FromBase64String` and byte-to-number decoding cost in Udon. Benchmark this in the batch project before settling the format.
4. **Recording on every client:** that every client recording at once is cheap enough. The recording side costs about 1 ms per second per jet, but 16 jets on every client needs checking.

## Steps

1. A read API on `TV_Recorder`: counts and array getters for `TV_Player`.
2. `TV_Table` and `TV_Player`: the clock, the frame stepping and Hermite interpolation. Test it headless against a recorded flight: the models should be exactly at the recorded positions on frame times.
3. Benchmark 16 aircraft on the table in the batch project.
4. `tableModel` on the vehicle recorders, the model pool and labels.
5. `TV_PlaybackControls`: the synced clock and the lock.
6. Synced start and stop of recordings, so every client has a copy.
7. Tracers, then events.
8. The compact format, then persistence, then VRCUrl loading.
