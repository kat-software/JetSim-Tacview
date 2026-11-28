# In-game playback plan

Replaying a recording inside the world: ghost aircraft fly the recorded paths, bullets fly again, and a timeline lets you pause, scrub and change speed. This is the plan, not the build. Open questions are at the end.

## What we already have

The recorder stores everything playback needs, in arrays it already holds in memory:

| Data | Where | Per entry |
|---|---|---|
| Frame times | `_frameTimes` | one float, about 4 per second |
| Positions, rotations, speeds | `_positions`, `_rotations`, `_speeds` | one per vehicle per frame, origin offset already removed |
| Static vehicle info | `_vehicleNames`, `_vehicleCallsigns`, … | once per recording |
| Bullets | each `TV_BulletSource` | spawn time, death time, sampled position and velocity, gravity scale |
| Hits | each `TV_BulletSource` | time, position, radius |
| Events | `_eventTimes`, `_eventKinds`, … | pilot, destroyed, take-off, landing, left, returned |

Positions are true world positions. During playback in a floating origin world, add the anchor's current position back before placing anything.

## Scope

**Version 1: replay the last recording, locally.** Only the player who recorded it sees the replay, from the arrays in memory. No networking and no loading. This is enough to watch a dogfight back and check it before exporting.

**Later, in order:**
1. Bullets and kill markers in the replay.
2. Loading an older recording, from the export text (see "Loading" below).
3. A synced replay that everyone in the instance watches together.

## Design

### Components (all in Runtime, flight-system agnostic)

- `TV_Player`: owns the replay clock and the timeline. It reads the recorder's arrays through a small read API on `TV_Recorder`, so the recording isn't copied.
- `TV_Ghost`: one per recorded vehicle, from a pool. It's just a transform with a mesh and a label. The mesh comes from the vehicle recorder: a new optional `ghostPrefab` field on `TV_VehicleRecorder`, falling back to a generic aircraft shape.
- `TV_PlaybackUI`: play, pause, scrub, speed (0.25× to 8×), and follow a vehicle.

### Moving the ghosts cheaply

Recordings are 4 frames a second, so the ghosts have to be interpolated. One `Update` in `TV_Player` moves every ghost, so there's no call into another behaviour per ghost (each one costs a VM exit and re-entry).

- **Find the frame pair** by stepping from the last pair, not by searching. While playing forward, that's at most one step per frame. Scrubbing does a binary search once.
- **Position:** cubic Hermite between the two frames, with tangents from the neighbouring frames. Straight lerp at 4 fps cuts the corners of turns visibly: a jet at 250 m/s covers about 60 m between frames.
- **Rotation:** `Quaternion.Slerp`, which is one extern call per ghost.
- **Budget:** about 15 to 20 Udon operations per ghost per frame. Benchmark 16 ghosts in the batch project before building the UI, and turn the `Update` off whenever playback is paused.

### Bullets

The recording has each bullet's spawn, velocity and death, and they fly in a straight line plus gravity. So a replay doesn't need to move bullets in Udon at all:

- Emit each bullet into a replay particle system with `ParticleSystem.Emit(EmitParams)`, setting position, velocity and lifetime (death minus spawn). Unity simulates the flight natively, with the same gravity.
- Bullets are emitted as the clock passes their spawn times, from a pointer into the sorted spawn list.
- Scrubbing backwards clears the particle system and re-emits the bullets alive at the new time, with their remaining lifetime.

### Events

- **Destroyed:** a short explosion effect and a kill-feed line with the killer's name.
- **Left and returned:** hide and show the ghost.
- **Pilot:** update the ghost's label.
- **Take-off and landing:** timeline markers only.

The timeline shows a tick for each kill, so you can jump to it.

### Recording and playback at once

Playback reads the arrays the recorder writes into, so starting a new recording would overwrite the replay. In version 1, `StartNewRecording` stops playback first. If we later want to replay one recording while making the next, the recorder needs a second set of arrays, which doubles the memory.

## Loading older recordings

Udon can't read files, so an older recording has to come back in through the network or player data:

- **String loading from a URL:** paste the export text somewhere VRChat allows string downloads from. `TV_Player` parses it in slices over several frames, like the export. Parsing text in Udon costs about the same per token as writing it, which the export benchmark measured at 3 to 5 µs. So a 30-minute, 8-jet recording would take about 2 seconds of parsing, spread over frames.
- **Persistence (player data):** this could keep the last recording across sessions, if it fits within the per-player storage limit.
- **The converter** could also write a compact copy of the export next to the `.acmi` file, ready to host for string loading.

These need checking against VRChat's current rules before we design around them.

## Synced playback (later)

The owner of `TV_Player` syncs the clock state: playing or paused, speed, and the recording time at a network timestamp. Everyone else computes the current time locally. The recording itself isn't synced, since it's far too big. Everyone has to have it, which means loading it from a URL, so synced playback depends on loading.

## Steps for version 1

1. Add the read API to `TV_Recorder` (counts and array getters), and have `StartNewRecording` stop playback.
2. Build `TV_Player` with the clock, the frame-pair stepping and Hermite interpolation. Test it headless in the batch project against a recorded flight, and check that ghosts match the recorded positions at frame times.
3. Benchmark 16 ghosts in the batch project.
4. Add `TV_Ghost`, the ghost pool and the fallback mesh.
5. Add `TV_PlaybackUI` to the Tacview prefab: play, pause, scrub and speed.
6. Add bullets, then events.

## Open questions for Kat

1. Should ghosts use the vehicle's own model, a simplified one, or one generic shape for everything?
2. Who controls playback: only the player who recorded, anyone, or the instance owner?
3. Does the replay happen in the world itself, so ghosts fly among live players, or in a separate area?
4. Is loading older recordings worth doing, and if so, where would recordings be hosted?
