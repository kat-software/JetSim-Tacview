# In-game playback plan

Players stand around a table with a scaled-down 3D map of the world and watch a recording play back on it: small aircraft fly the recorded paths, tracers fly again, kills show up on a timeline. Controls work like ProTV's: anyone can use them until someone with permission locks them.

This is the plan, not the build. Things to check before building on them are under "To verify".

## Decisions

| Question | Answer |
|---|---|
| Where | On a table, as a scaled-down 3D map |
| Models | The world creator supplies the map and a simplified model per aircraft type |
| Who controls | Like ProTV's lock: unlocked, anyone can; locked, only the instance owner and an allow list, and the master while the instance owner isn't there |
| Recording | Entirely local. Nothing about starting or stopping a recording is synced |
| After recording | The recorder previews it on the table, just for them, and can trim it |
| Sharing | From the preview, the recorder plays it for everyone. That sends the trimmed recording over the network and saves nothing |
| Export | A button exports the recording on the table, or your new one that isn't saved yet, to the log for the converter |
| Saving | A separate flow saves recordings to a list in persistence, in the compact format |
| Older recordings | Loaded from the saved list or a VRCUrl |
| Storage | Saved recordings may use up to a set budget of each player's 100,000 bytes of player object data, 50 KB by default |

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

## From recording to the table

Recording stays on the recorder's own client, and nothing is synced until they choose to share:

1. **Record:** start and stop are local. Nobody else's client records anything.
2. **Preview:** when the recording stops, the recorder can open it on the table. The preview is local: its controls aren't synced, and nobody else sees it. A shared replay keeps running for everyone else. When the recorder leaves the preview, their table goes back to the shared replay at the synced time.
3. **Trim:** in the preview, start and end handles on the timeline set the part to keep. Trimming in the preview only moves the handles; nothing is re-encoded until the recording is shared, exported or saved.
4. **Play for everyone:** sends the trimmed recording to everyone and shows it on the table with the synced controls. It needs control permission, since it replaces what everyone sees. It saves nothing (see "Sending a recording").
5. **Export or save:** from the preview, the shared replay, or straight after recording, a button exports to the log and a separate flow saves it to the list.

If a player has no recording to show, the table says so instead of showing an empty map.

## Sending a recording

Playing for everyone sends the trimmed recording, compact-encoded, through a synced `byte[]`:

- **Never null:** every synced array, here and in the player object store, starts as an empty array (`new byte[0]`), and clearing one assigns an empty array. A synced array that's null fails to sync. A headless check confirms each one is non-null after Start.

- **The sender:** takes ownership of a manual-sync sharing behaviour, sets the bytes and a share counter, and serializes once. The calculator's "Time Estimation" tab measured one serialization arriving at about 8 KB a second: under 5 KB in 0.1 to 0.5 s, 23 KB in about 2.5 s, so 27 KB (10 minutes of 4 jets) in about 3.4 s, 76 KB in about 9.5 s. So the table shows that it's sending.
- **Everyone else:** decodes the bytes in `OnDeserialization` when the counter changes, over several frames, then follows the synced clock. Until it's decoded, their table says it's loading.
- **Late joiners:** receive the last synced bytes automatically, so they see the shared recording too.
- **Too big:** one manual-sync serialization carries at most 280,496 bytes, less a 12-byte script header (from HappyRobot's [VRChat Data Sizes Calculator](https://docs.google.com/spreadsheets/d/1WXrHxJQW_evivVpajzLnrZnmu0otWxVsBsfUZiQXLFg/edit?usp=drivesdk)). That's about 2 hours of 4 jets, and about 35 s to arrive at the measured rate, so most recordings go in one. A bigger one is sent in chunks, one serialization each, with the chunk index synced. Trimming is the way to make it smaller.
- **The sender leaving:** the synced bytes stay with whoever VRChat gives ownership to, so the shared recording stays on the table.
- The sender plays from the same decoded bytes as everyone else, not from their full-rate recording, so everyone sees the same thing.

Built (`TV_SharedRecording`, with `TV_RecordingChunk` children and a `TV_CompactReader` on the same object):

- **Chunks:** each chunk is a manual-sync behaviour with a synced `byte[]` of up to `chunkBytes` (200,000 by default), plus the share's ID, its index and the chunk count. Each chunk is its own synced variable, so late joiners get every chunk, not only the last one sent. A client puts a share together once every chunk it needs has the same ID, then decodes it. Add chunks to share longer recordings: at 200,000 bytes each, one chunk holds about 70 minutes of 4 jets.
- **Separate from the controls:** the bytes aren't in `TV_PlaybackControls`, or every play, pause and seek would send the whole recording again. The controls sync the share's ID instead, and the shared replay loads once this client has decoded that share. Until then the table says it's loading, with the synced clock running on.
- **Play for everyone:** `PlayForEveryone` (or a button on `_PlayForEveryone`) works only from the preview, for players who can use the controls. It encodes the trimmed preview over several frames, sends the chunks, closes the preview, and shows the share paused at the start. A recording too long for the chunks isn't sent; the status text says how big it is and asks to trim it.
- **IDs:** a share's ID is the server time when it was sent, so it's new, and different from anyone else's sharing at the same time.
- **Lock:** chunks refuse ownership requests the controls would refuse, so nobody can replace the shared recording while the controls are locked.
- **Recording while encoding:** the recorder won't start a new recording until the writer is done, since it would write over the arrays the writer reads and the share would be lost. `CanStartRecording` says when it can.
- **Tested headless in ClientSim:** sharing a trimmed preview over 2 chunks, the sender decoding and showing it, a too-long recording not being sent, and a receiving client putting the chunks together, decoding and showing them. The synced arrays start empty. Two real clients, late joiners and the lock refusing a non-privileged player still need the VRChat client.

## Components (Runtime, flight-system agnostic)

- **`TV_Table`:** the map. A root transform, the world point at the table's centre, and the scale, such as 1:2000. It turns a world position into a table position: `mapRoot.TransformPoint((worldPosition - worldCentre) / scale)`. Anything outside the map's bounds is hidden. Its **View Radius**, in metres, is how far the table shows things; it's the world creator's, not a preference.
- **Zoom** is each viewer's own and isn't synced. The map content, positions and models all scale together, and the table's middle follows the middle of the aircraft sideways: each counts by its speed, in full from 50 m/s, so parked ones barely do. With `followHeight` the lowest flying one in view stays just over the table too. It's worked out once per frame pair and follows the same kind of curve as the aircraft, easing in over a second or so, so it doesn't snap when someone dies. Past the edge, aircraft are hidden, tracers end about there, and the shaders of the map and trails cut themselves off. They get the map root's matrix only when the table moves. At 1× nothing is different.
- **The fit and the slider:** the zoom shown, `ShownZoom`, is a fit times the viewer's own zoom, `Zoom`, which the slider and `SetZoom` set. So the slider is relative to the fit, and fitting never moves it. Its middle is the fit, the left end 100 times closer and the right end 100 times further out: a value v a distance d = 1 - 2v from the middle gives 100 to the power of d·|d|, so steps are fine near the fit and quick at the ends. The zoom shown stays between the whole map and 100×. The text says the slider's zoom, 100% at the fit. With **Zoom to Fit** on, the fit is worked out every frame from where the models are drawn then, from the pair's curves: with both focus slots full, the further of the two from the table's middle is at the edge of the part of the view that doesn't fade, with 30% to spare; otherwise it's the moving aircraft's root mean square distance from the middle, times 1.6, a bit more than holds 80% of a round crowd. Each counts by its speed, in full from 50 m/s, worked out at each frame and blended between them, and by how faded it is, so one dying or landing leaves it smoothly. The busy area counts a thousandth of an aircraft, so there's a fit with nothing moving. With it off, the fit is `BusyZoom`: when a recording loads, it takes the moving aircraft's distances from their speed-weighted middle over 32 frames across it, and zooms so 80% of them, with a quarter to spare, are in the part of the view that doesn't fade.
- **A zoom without laying it all out again:** laying everything out for a zoom is slow, so a new zoom only scales what's laid out. The shaders get it through the map matrices `UploadMap` gives them: scaled by the new zoom over the one the frame pair's curves were worked out at, they spread the vehicles out without making them bigger, and `_Udon_TV_View.z` makes the models as much bigger as they'd be laid out again. The map content and trails take the new scale on their transforms, tracers and decoys are emitted at the scale they were laid out at and their systems' transforms scale them to the zoom's, and what Udon places each frame, weapons, explosions and links, uses the new scale. The next frame pair's curves are worked out at it. Only when the zoom is twice or half the tracers' scale, or it crosses into or out of a zoom of 1, is it all laid out again, which doesn't move anything. Vehicles are kept on half as far again past the view, so zooming out before the next pair doesn't leave them hidden.
- **`TV_Player`:** the replay clock and the reading of the recording. One `Update` moves every model, and it turns itself off while paused.
- **`TV_PlaybackControls`:** play, pause, scrub, speed (-8× to 8×, backwards below 0), and the lock. It syncs the clock state.
- **Models:** the model databases are in Tacview's format: XML files in `Database/Default Properties` whose objects name vehicle types and object types, each with a shape, an OBJ file in `Meshes` or a model's asset path. An object takes the shape it doesn't have from its `Base`. `TV_ModelImporter` reads this package's database, any other package's and the project's, makes a prefab of each OBJ shape the picked groups use, and on build gives `TV_Player` two lists: names with their models, and object types with theirs, the most tags first, then the deepest object, so `Air+Rotorcraft` comes before `Air`. A type's object type is kept in the recording. An object's types are its own criteria, not its Base's: DCS writes `Ground+AntiAircraft` without `Vehicle`. The old `tableModel` on `TV_VehicleRecorder` is hidden and moved into the project's `World.xml` on build. An OBJ's `Transparent.` objects, rotor and propeller discs, become children named Rotor Disc that share one unit disc mesh and `TV_RotorDisc.mat`: the Fade shader with its colour per instance, 25% `_Opacity` on top of it, and no depth, so every disc on the table is one instanced draw however many there are, and fades and takes the side's colour with its model. The outline baker leaves out parts that don't write depth. Made prefabs carry an asset label, so ones made before the discs are made again. A type looks for its exact name, then for its key: its name in lower case without spaces or `-_/.()'`. Then it cuts its name at each of those marks, from the end, and looks for the key of what's left, down to three letters, so `F-16C_50` finds `F-16C` but `Su-27` never finds `Su-2`. Each look is one `Array.IndexOf`, and it runs once per vehicle when a recording loads. Types without a match by name get the first object type whose tags it has all of, and only then the player's fallback model. Weapons do the same, with the missile, ground missile and bomb models as their fallback, and share one pool of models. Each vehicle slot keeps its model between recordings and replaces it only when the type's model changes.
- **Merging labels:** `TV_Player.LabelGroups.cs` folds labels that overlap on the viewer's screen into one. Udon can't ask the shaders where they drew a label, so it works out each label's panel from the viewer's head as `TV_Placement.cginc` places it, from its curve, rise, size and the map, as a rectangle over its distance. Labels go into a hash grid whose cells are twice as big as the biggest label in the pass before, so a label only checks the leads in its own cell and the three next to the corner it's nearest; that took a step from about 87 to 68 µs against checking all nine around it. Each overlaps the first lead it finds or starts a group; a focused one, or else a nearer one, takes the group over. It does 12 labels a frame, so 200 take 17 frames, and shows a pass's groups when it ends: labels folded into another hide, and a lead whose group changed writes its text again with a last line such as +3 more. The pass keeps the head pose it started with, and each step the clock and map it has then. Turning it off shows every label again. Headless on Unity 6, a step costs about 35 µs in a DCS recording of 242 vehicles and 30 µs in one of 125, and a pass's last step, which also shows the groups, about 160 and 85 µs. In the first, seen from the head, merging took 48 labels with 136 overlapping pairs down to 15 with 2.
- **Tested headless (merging):** in both DCS recordings, far fewer labels overlap from the viewer's head; every hidden label's lead is shown and ends with +N more, N its group's other members; an aircraft put in a focus slot keeps its own label; and turning merging off shows every aircraft's label again, without the count.
- **Labels behind labels:** a label's panel writes depth and marks itself in the stencil's bit 16. Text behind one is drawn in a pass of its own, as faint as the panel is see-through (`_Udon_TV_LabelSeeThrough`, one minus the label opacity, which `TV_Player` sets), so a label shows through the one in front as it should. The text goes over the front panel rather than under it, which is close enough.
- **Labels:** an optional label prefab with a TextMeshPro, shown above each model with a line for each thing the viewer's preferences turn on, under Tacview's names and without units, as Tacview writes them. They're worked out from the frames within a second, as Tacview documents, except TAS and, in your own new recording, G, which are recorded. CAS is worked out from TAS and the standard atmosphere with Tacview's documented formula, and IAS is the same, since nothing says an aircraft's instruments are off. The panel is sized from the number of lines and the longest one's characters, because Udon can't ask a text its size. DTB is to the nearest aircraft of another colour that's present and alive. ADV is `AdvantageAt` in `TV_Player.Advantage.cs` against the other focus slot's aircraft, when the aircraft is in one, or else the nearest aircraft of another colour at that frame: each nose's angle to the line between them counts all the way within 30° and not at all from 90°, offensive is how much it points at the other times how much the other points away, defensive how much the other points at it, and ADV is offensive less defensive, OFF from 25%, DEF from -25%, NEU between, written as -40% (Defensive), 5% (Neutral) or 60% (Offensive) over a bar, without a name, and ?% (None) with no one to be against, below 0 when defensive. HP and fuel are always bars too. The bar fills from its middle, right in green when offensive, left in red when defensive and either way in grey when neutral; `_AdvantageBar` gives the shader how much, from -1 to 1, and its line. Changing the slots writes the labels again. A label's text is rebuilt once per frame pair, one label a frame. Every label gets the same upright rotation facing away from the viewer's head, so it costs one extern per label. While paused, Update stays on only to turn the labels. VRChat names often use full-width and other uncommon characters, so the label's font needs fallback fonts that cover them.

## Moving the models

Recordings are 4 frames a second, so models are interpolated between frames:

- **Frame pair:** step on from the last pair instead of searching, which is at most one step per frame while playing. Scrubbing does one binary search.
- **Position:** cubic Hermite between the two frames, with tangents from the neighbouring frames. A straight line would cut the corner of every turn: a jet at 250 m/s covers about 60 m between frames, which is noticeable even on a table.
- **Rotation:** `Quaternion.Slerp`, one extern call, then rotate by the table's rotation.
- **Cost:** measured headless on Unity 6 in ClientSim with 16 jets: about 31 µs per Update while playing (50 µs in one slower run), and about 85 µs for a seek, which works out the curves for a new frame pair. Playing works out a new pair 4 times a second. With labels, a playing Update costs 49 to 90 µs, a seek about 105 µs, and a paused Update, which only turns the labels, about 13 µs. With labels and deaths (one in the recording), a playing Update costs about 58 µs and a seek about 124 µs. Caching each curve as a `Matrix4x4` of its polynomial coefficients, as Varneon's VUdon-Splines does, makes the position one `MultiplyPoint3x4` per jet instead of four scales and three adds. That brought a playing Update from about 59 µs to about 51 µs, with seeks unchanged at about 125 µs. Seeks then went from about 126 µs to about 92 µs: the Hermite weights of the four frames are the same for every jet in a pair, so they're one basis matrix per pair, and each jet's curve is a `Matrix4x4` of its four points times it. A `Bounds.Contains` does the on-map check. A seek more than a pair forward now searches, instead of stepping pair by pair, which on a long recording took thousands of steps.
- **In the shaders:** Udon doesn't move the models, outlines, lines or labels. They stay parked under the map root, and a `_TVVehicle` in each renderer's property block says which vehicle it is. Once per frame pair `TV_Player.Placement.cs` writes every vehicle's curve and its newest rotation into a float texture, `_Udon_TV_Placements`, and each frame sets only how far along the pair the clock is. `TV_Placement.cginc` reads it with `Load`, evaluates the curve, slerps the rotation as `Quaternion.Slerp` does, and fades the whole vehicle by where it is in the view. Udon still evaluates the curves for the distance lines, and for the edge checks when those are on.
  - **The texture:** five texels a vehicle, 256 vehicles to a row: the curve's x, y and z rows, then two rotation slots. Playing on to the next pair, the new pair's first rotation is the last pair's second, so only the new one is written, into the slot the old first was in, and `_Udon_TV_Turns` says which slot is first. A texture instead of shader arrays, which hold 1023 at most and would need 64 KB constant buffers on Quest: a vertex shader reads a texture on Quest too, and it holds any number of vehicles. The passes that place need `#pragma target 3.5` for `Load`.
  - **Labels** face the viewer from their own place, upright where they can be: seen from above they tip back to keep facing them, and from straight above, as VRChat's drone can be, their top turns to the viewer's up. The viewer is the point between the eyes in VR (`unity_StereoWorldSpaceCameraPos`), so both eyes see a label turned the same way, the mirror's camera in a mirror (`_VRChatMirrorCameraPos`), and any other camera, such as VRChat's camera or drone, itself. The distance on a line from one aircraft to another is placed halfway between them, and drops along its own up, so its middle stays on the line however it's turned. Lines, outlines and trails still face each eye: a line facing each eye looks like a tube to both, and each eye sees its own outline, so both still fuse.
  - **One table at a time:** globals are the world's, so only one table's replay shows. Walking up to a table, or picking up its tablet, puts it on view, and the table that was sends itself to sleep as if the player had walked away. With more than one table, the build fails unless each has a zone, since a table without one is always on.
  - **Setup:** every model, and the label, lines and outline prefabs, need materials whose shaders place them: Tacview's, or ones that include `TV_Placement.cginc`. The build fails with a list of the ones that don't. Weapons and explosions are moved in Udon and need nothing.
  - Placed renderers get bounds of 100 km, so they aren't culled where they're parked.
  - The model places match the Udon ones exactly, and the rotations to within 0.0005 in quaternion units. Headless on Unity 6, with DCS recordings, the median playing Update went from 2.0 to 1.25 ms for 219 aircraft on the table, and from 0.29 to 0.16 ms for 33. At 8x the units recording barely changed (1.29 to 1.20 ms), since there most of the time goes to the trails.

## Tracers

Bullets fly in a straight line plus gravity, so a replay doesn't need to move them in Udon:

- A replay particle system simulates in the table's space. Each bullet is emitted with `ParticleSystem.Emit(EmitParams)` at its scaled spawn position, with its velocity divided by the scale and its lifetime from spawn to death.
- Gravity is in world units, so the replay system's gravity modifier is the bullet's gravity scale divided by the table scale. Then the arcs match.
- Bullets are emitted as the clock passes their spawn times, from a pointer into the sorted spawn list. Scrubbing back clears the system and re-emits the bullets alive at the new time.
- At 1:2000 a tracer moves about half a metre a second, which reads well on a table.

Built (`TV_Player.Tracers.cs`), with a `tracerPrefab` particle system on the player:

- **Gravity:** a particle system has one gravity modifier, so the player makes one copy of the prefab per gravity scale in the recording, under the map root. Each copy's modifier is its gravity scale over the table scale, times the recording's gravity over the world's.
- **Emitting:** bullets are sorted by spawn time when a recording loads. While playing, each step emits the bullets whose spawn times the clock has passed, at their position and velocity for that moment, worked out from the sample with gravity, and with the rest of their lifetime. A seek, or a step of more than half a second, clears the systems and emits the bullets alive at the new time instead.
- **Speed:** the systems simulate at the replay's speed, and pausing sets it to 0, so tracers freeze with the models.
- **Both sources:** the preview reads the bullet sources' full-rate arrays; a shared recording reads the compact reader's.
- **The prefab:** simulates in local space, emits nothing by itself, and has room for every bullet in the air at once.
- **Drawing:** `TV_Tracer.shader` draws each tracer at least a pixel wide and long, as see-through as the part of the pixel it really covers, with its sides and ends fading over a pixel, so a far tracer fades instead of breaking into dots, and an angled one has no steps. The renderer gives each corner the particle's centre and velocity as extra streams (Position, Color, UV, Center, Velocity, in that order; `TV_TableBuilder.Stretched` sets them). The centre is the tracer's front, and its length is the renderer's Length Scale times its width, with Velocity Scale at 0, which the shader's `_LengthScale` has to match.
- **Not yet:** bullets don't stop at hits on the table the way the converter ends them in Tacview, and bullets off the map still show.
- **Tested headless:** a system per gravity scale, the gravity modifier, positions after a seek (exact), dead bullets cleared, emitting while playing, and the speed following play and pause.

## Preferences, lines and outlines

- `TV_Preferences` has a bit per setting in one whole number. A declutter level is a profile that sets all of them; changing one makes the level Custom. A saved level other than Custom loads as what that profile is now, so changing a profile in an update reaches everyone who chose it.
- **How things look** is a second int, `JetSimTacview-Display`: a version, a bit for the outline, one that was enlarging and is now unused, and 4 bits each for the steps of the text size, the scale, the thickness, the trails' opacity, the UI sounds and the haptics. A step of 0 for the last two, from before there were any, loads as 100%. Saved before there was an opacity, its step is 0, which loads as 20%. The level has nothing to do with it. `TV_Player.Sizes.cs` applies it.
- **Sizes:** aircraft, weapons, explosions, trails and lines all take `_objectScale`, which is Model Scale, or 1:600 if that's bigger, times the viewer's scale. It's worked out again with the zoom, and changing it places everything again as a zoom does. Trails get wider in their shader (`_WidthScale`). A label is at least 0.35 of its aircraft's half span above it, so it clears a big one. Tracers, flares and chaff stay as they are.
- **Tested:** aircraft, missiles and trails at five combinations of zoom and scale are the size they should be, labels at 150% and 400%, the outline's width on both its materials, every row of the window, and saving and loading all of it.
- **Saving:** one int in player data for the level and settings, `JetSimTacview-Preferences`, with a version and the level, a second after the last change or when the window closes. Nothing is written before the player's data has loaded, and a change made before then wins over what was saved. Every table hears about it through `OnPlayerDataUpdated`, so all of them show the same.
- **The window** is buttons in a scroll view. The shade around it is a button that closes it, beside the panel rather than its parent, since a click that nothing in the panel takes goes to its parents. The menus open in place, as rows under theirs, since TextMeshPro's multi-select dropdown isn't in the version VRChat's Unity 2022 has.
- **Sounds and haptics:** `TV_UIFeedback` on the canvas. Udon isn't told when a pointer comes onto a button, and an EventTrigger on one takes the drags that scroll its list, so it reads each button's tint, 16 buttons a frame: one that isn't normal is pointed at, pressed or disabled, and pointed at is the one that's interactable when it starts. So the 76 buttons on the table take 5 frames. Clicks are a second entry in On Click, except for the preferences' settings, whose sounds come from `TV_Preferences`, which knows whether they went on or off. Each sound varies by 5% in pitch and 10% in volume, and the hover sound has a source of its own, so a click doesn't change its pitch. A step is 10% higher going up and 10% lower going down, and up to 20% higher or lower by how far up its value is, besides that. They're heard only by the player who made them, as loud wherever they stand.
- **World defaults:** each default is in the units the window shows, and the nearest step is used. They apply on Start, before what's saved is loaded, and on a reset, which then saves them, since player data can't be deleted. So a later change to the world's defaults doesn't reach someone who reset, except through a declutter level. A build step copies the sounds', haptics' and icons' defaults to the other UIs, such as the runway panel's. The reset button asks by changing its label, and closing the window or 4 seconds is a no.
- **The view** is a cylinder around the table's middle with the `TV_Table`'s View Radius, 10 m by default, and the outer 20% of it fades out. It was a preference until 4 December, and became the table's so a world can be built around a fixed size. Terrain, trails, lines, tracers, flares, chaff, missiles and bombs fade in their shaders (`ViewShare`), aircraft and labels in their shaders too, as one piece each, and explosions in Udon in 16 steps. Weapons share one copy of their material that knows the view. Tracers that could fly into view are emitted before they do. Terrain is opaque, so it can't blend with the sky: the Map shader stops where the fade starts, and the Map Rim shader draws the rest after everything opaque, from a second material the renderer only has while the map reaches that far. The Map shader has a shadow caster of its own that stops where it does. The fallback's cast the whole map's shadow, and on PC wrote the whole map into the depth texture the main light's shadows are worked out from, so past the view, shadows were worked out on hidden terrain instead of on what's really there. The Map Rim shader casts none, and models and everything else on the table are blended, so they cast none either.
- **Labels' bars** are drawn by the panel's shader behind the white text of their lines, so they're no more renderers. The panel's outline and background are each drawn as strong as the part of a pixel they cover, so an outline thinner than a pixel is faint instead of broken up or thicker.
- **Timeline marks:** kills, take-offs and landings as high as the timeline, missile launches (orange) and bomb releases (violet) two thirds, and where shooting starts after 2 seconds without any (yellow) lower. Shooting is found once the bullets are sorted, so those come a moment after the rest.
- **More preferences** are an int of their own, `JetSimTacview-Looks`: label opacity, text opacity and line thickness, 4 bits each, and three switches. Bits 12 to 15 were the view radius; saves from before 4 December can still have them set, and they're ignored. Fitting the focus slots and labels at the top right are the display's bits 2 and 3. The top four bits of each saved int are its version, so nothing can go there: fitting was briefly the looks' bit 28 on 2 December, which made a save read as version 2, and those are read as version 1 again.
- **Sharing preferences:** Export writes JSON to a `TMP_InputField`: `format`, `version`, then `level`, `labels`, `display`, `looks` and `icons` as the numbers they're saved as, and `keys`, each action's key code by its name, 0 for none. Import reads the same, as loading a save does, so text from an older version reads as its saves would. It keeps the player's choice of the table's view, and a key that's there twice stays with the first action. Anything else, or text that isn't JSON, is refused and the field says so.
- **Labels at the top right:** the panel and text start a little right of the label's place, which is above the aircraft as before. Where the lines start is its own setting, Label Text on the Left, the looks' bit 27: the speed step only needs three bits, so its mask is 7. The text is always as wide as the panel, so `<align=left>` starts each line at its edge.
- **The tablet** (`TV_Tablet`) is a kinematic VRC pickup that isn't synced, with grips around the UI so lasers reach it. The controls are near while the player is in the zone or with the tablet, a bit each. It looks whether the player is near once a second at home and twice a second away from it.
- **Keybinds** (`TV_Keybinds`) look at the bound keys each frame, and not at all while none are. They're saved as two bytes an action, `JetSimTacview-Keys`, so actions can only be added at the end. Udon has no arrays of key codes, so they're numbers cast to them.
- **Backwards:** the clock runs down, and everything else follows from its time. Tracers are emitted as the clock passes their deaths, with their velocity turned around; gravity is the same either way, so they fly back exactly. Flares and chaff have drag, which doesn't go backwards, so they're placed again every frame. A frame takes 0.13 ms instead of 0.05 in the test's busiest moment. A replay that's back at the start has stopped, as one at the end has, and playing again goes from the end.
- **Sorting recordings:** the entries stay newest first, as everything else uses them, and `_order` says which one each row shows, so a selected recording stays selected. It's a binary insertion sort, at most about 1,600 comparisons for the 200 recordings a list can show. Equal ones stay newest first either way round, and unreadable ones go last by date, author and duration. When one was last saved isn't stored: it's their order in the list, so saving over one takes it out and adds it at the end. Saved as an int, `JetSimTacview-Sort`.
- **Disabled buttons:** a button's tint only reaches its background, so `TV_Utils.SetInteractable` also fades the button's CanvasGroup to 25%, about half as bright in linear colours, which dims its text and icon. Nothing runs each frame for it.
- **Credits** is a panel over the preferences, with who made what's in the package, and the licenses' names. It's plain text in `TV_TableBuilder`, and the same as the README's.
- **Which hand:** Udon isn't told that either. Each hand's laser is worked out from its tracking data, with the start and angle Kat Dual Laser measured for VRChat's on PC and Quest 2, and the one that's on the button pulses. If that's both or neither, it's the active hand: the one that last used its trigger or grip. Tested headless with lasers aimed at, beside and away from a button, in every roll, but not in VR.
- **Icons:** `TV_UIIcons` on the canvas. Each pack is one 1024 x 512 texture with the same 32 icons in the same places, white on clear, 12 pixels from their cells' edges. A RawImage shows one by its UV rect, so changing packs only changes the textures of the 51 images. The pack is an int of its own in player data, `JetSimTacview-Icons`. Play, show and lock show what a click does. The pictures were drawn from the packs' SVGs in a browser.
- **Cost:** about 15 µs a frame at the table, also with nothing on it, and 0.5 ms when its UI comes on (headless, Unity 6). It's off further than 12 m away, for the panel by the runway.
- **Sounds and haptics tested headless:** hovering, leaving, pressing and disabled buttons, with the buttons' own pointer events, the listeners of all 77 buttons, dragging on a row, the steps, off, and saving.
- **Lines:** the lift vector solid red, the waterline (where the nose points, Tacview's heading line) dashed in the side's light colour, and the 3-9 line solid in the light colour. Tacview has no 3-9 line. They're one mesh of three quads, a child of each model scaled to keep its length on the table, 6 cm for the lift vector, until 60 m at the map's scale is longer. Nothing moves them in Udon: `TV_Lines.shader` places them with their aircraft, turns each quad towards the viewer, dashes the waterline, cuts them at the table's edges, and leaves out the ones that are off.
- **Tested headless:** every row, the menus, the profiles, Custom, saving and loading again, and changes reaching the labels and lines. At zooms of 1, 14 and 100 the lines are as long as they should be, along the model's own axes. CAS for an aircraft in a test recording is 354 against 353.6 from the formula Tacview documents.
- **Outlines:** a white line around each aircraft, as Tacview draws around selected objects: about a pixel wide in its pictures, whatever the distance, and only around the outside. `TV_OutlineBaker` makes a mesh per model on build: a quad for each edge of the model, with its two faces' normals, then the model as one with smooth normals. `TV_Outline.shader` draws a line along the edges where one face is towards the viewer and the other away, and the model is drawn after it, so only the outer half shows. It's a child of the model, and the outline shaders place it with it. It's 1.5 pixels wide at 1440 pixels high and grows with the resolution, but never more than 12% of half the model's length, so a small aircraft keeps its colour. Both follow the viewer's thickness.
- **Distances:** `TV_Player.Links.cs` draws a line from each aircraft to the nearest living one of another side, with the distance on a label halfway. Who's nearest is worked out once per frame pair, one aircraft a frame while playing and all at once while paused. The lines use the Lines shader with a mesh of one quad, scaled to the distance, and the labels are copies of the label template. They need both aircraft over the table. Headless with 16 jets, the whole player went from about 135 to 170 µs a frame (medians of two runs) with 3 of them drawn.
- **Weapon trails:** `TV_Player.WeaponTrails.cs` makes a mesh of a weapon's whole flight when it's first shown, one weapon a frame, from its samples (at most 96 of them) or its fall (32 steps), and `TV_WeaponTrail.shader` draws the part that's recent as a line as wide as the aircraft's lines, in the launcher's light colour. It stays after the weapon is gone, for as long as the aircraft's trails.
- **Weapons** have the outline too, from the missile and bomb models' own meshes. Theirs isn't limited to a part of their length: at a zoom of 100% a missile is 0.6 mm long at 200%, so it's the outline that shows it.
- **Anti-aliased** as the lines and trails are. Where edges are short, many lines lie over each other, so each is fainter. Against the model's shape grown by the line's width, with 36 samples a pixel, the hull used before to this, for the SF-1 in 24 places at each zoom:

| Zoom | Error, no MSAA | Error, 4x MSAA | Brightness |
|---|---|---|---|
| 100 | 41.1% to 21.0% | 24.2% to 10.7% | 84% to 101% |
| 30 | 38.0% to 22.5% | 20.8% to 13.0% | 88% to 97% |
| 10 | 38.9% to 25.5% | 18.2% to 15.7% | 94% to 95% |
| 4 | 86.0% to 60.5% | 28.7% to 32.4% | 100% to 120% |

- **Before:** the hull was the model pushed out along baked smooth normals. It was thinner than it should be between those, and its edge had nothing to fade by. Other ways that were measured: pushing out the model's own normals left 25 to 40% of the outline missing, and scaling it from its centre 57 to 61%. Eight shifted copies with a stencil were as complete, for 9 times the triangles, and stencil bits can clash with other shaders in the world.
- **Over other aircraft:** a second material, `TV_OutlineDepth.shader`, writes the outline's depth before the models, so a jet further away isn't drawn over the line. It's half the aircraft's length further back than the outline; at the outline's own depth a wing's line would also be drawn over the fuselage behind it. Measured over 27 overlapping pairs: 2.5% of the line missing, where it was all missing without, and 0.05% of a jet's own pixels white, where the true depth gave 5.5%. So aircraft within about half a length of each other may get no line between them, nor do ones that close to the ground. The colour isn't moved back, or parked aircraft's outlines would be under the ground.
- **Models write depth:** `TV_Fade.shader` is the Lambert lighting written out, since a surface shader that blends never writes depth. Against the surface shader it replaces, on a box under a directional, a pixel and a vertex light, with and without fog and fading, no pixel differed. A jet's parts that were drawn in the wrong order went from 0.70% of its pixels to 0.01%. Labels, tracers and explosions behind a model are hidden by it now. Explosions have **Write depth** off, so they don't hide what's in them.
- **Under the terrain:** nothing is hidden by it. The terrain sets stencil bit 64, and the models, outlines, labels, text, lines, trails, weapons and tracers have a second pass that draws at 60% (`_BEHIND` in `TV_Pixels.cginc`) where they're behind something and that bit is set. So only the terrain lets them through; a wall or a player in front still hides them. What's written into depth in front of the terrain clears the bit, or a jet would show through another jet. Aircraft under the terrain are drawn as one colour from their outline's mesh, `TV_Behind.shader`, each pixel once. Text has its own shader, `TV_Text.shader`, since TextMeshPro's can't have a second pass. The terrain's queue is 2500, so that's before everything here.
- **Drawing order:** the outlines (2993), their depth (2994), the models (2995), the trails (2996), the lines (2997), the labels' panels, tracers, flares, chaff and explosions (2998), and text (2999), so each shows where it's nearer. UI is at 3000 and doesn't write depth, so it has to come after all of them to cover what's behind it. Text has its own material for that, `TV_Text.mat`; a sorting order, which it had before, put it over every UI. A trail starts in the middle of its aircraft, so its last 0.3 seconds are drawn 1.3 half widths further back, easing off by 0.8 seconds, and the aircraft covers it. Trails are nearly opaque, so one hides an aircraft behind it. Tested on the table with the SF-1 at 60 m/s: the lift line shows over its jet in all 62 places where it's nearer, where none did before, a trail covers a jet 5 cm below it, and from six sides a jet's own trail covers no more of it than before (3.5% at most, at its edge).
- **Opaque models:** materials with a render queue before 2995 are copied once each, with that queue, so every model covers the inside of its outline. Drawn that late, opaque ones don't receive shadows and aren't in the depth texture.
- **Limits:** a dying aircraft's outline is gone a fifth of the way through its fade, since it would show through.
- **Outlines tested headless:** each model has its outline, of the model's own size, white appears around the jet with it, and the preferences turn it off and on and change its width.

## Anti-aliasing

Lines and trails are anti-aliased in their shaders (`TV_Pixels.cginc`), whatever the MSAA:

- **Thinner than a pixel,** they're drawn a pixel wide and fade by how much of it they'd cover, so they keep their place and brightness instead of breaking up. Edges fade over a pixel. The geometry is a whole pixel bigger than what's drawn, or MSAA samples outside it would dim it.
- **Lines** know their width in pixels from the depth at each end. Dashes are averaged over the pixel, so ones too small to see become a half see-through line, and ends fade too.
- **Lines along the ground** are as near to the viewer all across as their middle, plus 2 half widths. A line turns towards the viewer, so its lower half was under the ground it starts from, such as a parked aircraft's. With one just on the ground, 42% to 53% of it was hidden, which left an edge with no fade. Now none of it is, seen from 30 degrees or steeper, and up to 5% from 15 degrees.
- **Trails** need to know which way they go on the screen, since one seen edge on is thin whichever way its wings point. So their mesh has a tangent, which `TV_Player` gets from the same curve as the position. The light edges underneath are averaged as well, and a trail of something that isn't moving isn't grown to a pixel.
- **Trails that turn more than they fly,** as in a spin or a tumble, have edges that go another way than the aircraft, so how it flies doesn't say how wide they are. They only get the pixel around them, along the wings, which the tangent's w says (how far turning moved a wing tip, against how far it flew). How far a pixel is from the edge comes from the triangle it's on. Before that, each row of such a trail had a width of its own, and showed as a light line. Against a ribbon 16 times as fine with 128 samples a pixel, with 4x MSAA: 18.5% to 4.7% error tumbling in place, 16.2% to 6.4% in a flat spin, 9.5% to 5.0% spinning down, 5.6% to 4.7% rolling and 1.2% to 1.0% in a turn. What's left is mostly that a twisted step's two triangles face different ways; twice the steps would take those to 3.6%, 4.2%, 3.9%, 4.0% and 1.0%.
- **The trail's front** fades over a pixel, but no more where what's drawn turns away.
- **Stereo:** the width comes from the projection, not `_ScreenParams.x`, which may be both eyes' in double-wide stereo. The outline does this too now.

Against a reference with 64 samples a pixel, over 12 steps of the camera within a pixel, for a 1,000 pixel high picture of the table, as the old shaders to the new:

| | Error, no MSAA | Error, 4x MSAA | Flicker, no MSAA | Flicker, 4x MSAA |
|---|---|---|---|---|
| Lines, near | 53.6% to 7.4% | 15.6% to 7.4% | 1.32% to 0.15% | 0.55% to 0.15% |
| Lines, far | 92.6% to 23.7% | 28.7% to 23.7% | 6.07% to 0.13% | 0.91% to 0.13% |
| Trails, near | 9.8% to 2.9% | 4.8% to 2.8% | 0.43% to 0.11% | 0.12% to 0.06% |
| Trails, far, zoomed out | 54.2% to 7.7% | 23.3% to 7.8% | 2.87% to 0.21% | 0.70% to 0.16% |

Error is the sum of the differences over the light in the reference, and flicker how much the total light changes between steps. Brightness is within 0.6% of the reference, and nothing shows more than 3 pixels from where the reference does. Every stereo variant compiles: double-wide, instanced and multiview, for D3D11, Vulkan and GLES3.

## GPU cost

Timed by RenderDoc, headless on an RTX 3090 with 4x MSAA, with 16 jets using the 1,000 triangle SF-1, all in view at a zoom of 1: 0.38 ms at 2560x1440, and 0.43 ms for a 2064x2272 VR eye. At a zoom of 14 with 3 jets in view it's 0.21 ms.

| Part | 1440p | VR eye |
|---|---|---|
| Terrain, 18,050 triangles | 85 µs | 94 µs |
| Labels, 14 draws | 121 µs | 118 µs |
| Models and weapons, 9 draws | 56 µs | 58 µs |
| Table top | 37 µs | 42 µs |
| UI | 33 µs | 55 µs |
| Trails | 18 µs | 17 µs |
| Outlines | 23 µs | 23 µs |
| Lines | 8 µs | 7 µs |

RenderDoc adds a few µs a draw, so parts with many draws cost less than it says. A lower **Terrain Resolution** on the `TV_Table` is fewer triangles.

The models and terrain are lit by the main light, vertex lights and light probes only. With a pass for a second directional light, models took 242 µs, since it splits up their batches, and terrain and table 294 µs. Without it, a second light costs nothing. The table top has its own shader for that, which looks like Standard.

## Trails

- A trail of the last 20 seconds behind each aircraft like Tacview's: as wide as its wings, banked with them, light on the aircraft's top side and dark on its bottom, with a light edge underneath, fading out with age. So it shows which way up the aircraft was all along it, also inverted or flying tail first. Where it turns more than it moves, as when taxiing round on the spot, it narrows to a line, so the wing tips don't sweep a fan over it. The colours are Tacview's own, from its Data-ObjectsColors.xml, and so are the models' and the labels' borders. One small mesh is a trail's steps along the frame gaps it reaches over, both its edges and nothing else, and `TV_Player` draws it once for each aircraft with GPU instancing (`VRCGraphics.DrawMeshInstanced`, every frame). It has as many gaps as 20 seconds take at the recording's frame rate, at most 125. The `Ribbon` shader works out from a vertex's index which gap and step it is, and from the instance which aircraft, then reads the frames around the gap from a texture: a ring of the frames the trails reach over, each vehicle's place and rotation, with their times. A frame is copied into the ring once, as the trails reach it, so while playing a new frame pair copies one row in. After a seek the rows go in within about a millisecond a frame, the newest first, and the trail reaches back as far as they have. Udon can't copy the recording's `Vector3`s into a texture natively, so each row is converted vehicle by vehicle. There are 8 steps a frame gap on PC and 4 on Quest.
- **Memory and triangles,** measured headless with a DCS recording of 242 aircraft: the trails took about 112 MB (5 meshes of 32-frame pieces, each frame's data stored 16 times, plus their staging arrays) and drew 620,000 triangles, 2,560 an aircraft, as every piece was drawn whole. Now they take 2 MB (a 48 KB mesh and a 1.9 MB texture) and draw 1,312 triangles an aircraft on PC, 318,000 in all, and half that on Quest. Both counts are for one pass; the shader has a second, for where the terrain is in front, which draws them again.
- A gap over 1000 m/s is a respawn, and gets no trail.
- **Tested headless:** at five times on a 10-minute recording, the trail is where the models are, within 5 cm, with its edges at their wing tips. Rendered straight from above and below, all 460 points sampled on a rolling, a banked and a tail-first aircraft are light where the top shows and dark where the bottom does.
- How it matches Tacview: from the picture in its documentation and its colour file. How fast it fades with age there is a guess.

## Events

- **Destroyed:** done for the table and Tacview. Recordings only store the Destroyed and Respawned events; the rest is worked out from them the same way in `TV_Player` and the converter's `Deaths` class:
  - The plane fades out over 1 second, then stays hidden until its Respawned event, or until its object turns back on. The SaccFlight recorder sends Respawned on `SFEXT_G_ReAppear`.
  - An explosion appears where it died, between the frames on either side. It grows to 60 m across in world terms, slowing as it grows, and fades out over 1.5 seconds.
  - On the table this needs an explosion prefab (a sphere 1 unit across with a transparent material), and fades through a colour property, `_Color` by default. Models with opaque materials don't fade; they vanish when the fade ends.
  - In Tacview the plane's fade is `Visible` steps every 0.05 s, since Tacview doesn't blend it, and `Visible=1` when it respawns. The explosion is a `Misc+Explosion` object with `Radius` and `Visible` steps as often. It's removed when it's done.
- **Left and returned:** done. A vehicle is hidden from its Left event until it returns.
- **Pilot:** done. Labels show the pilot at the clock's time. An empty name is the pilot leaving, shown as Unoccupied here and in Tacview.
- **Flares and chaff:** kinds 7 and 8, with how many in the killer's place. Where they go is worked out from the aircraft in `TV_Player` and the converter's `Decoys`, the same way: 50 m/s down and out, slowing at 1.5 per second, for 5 seconds. The SaccFlight recorder hears `SFEXT_G_LaunchFlare`.
- **Hits:** kind 9, the victim and the attacker, from `SFEXT_G_BulletHit`, at most five a second from one attacker. They're in every kind of recording, unlike the bullet source's hit positions.
- **Kill feed:** done. An optional `killFeedText` on the player lists the kills of the last 6 seconds, up to 4, as "Callsign (pilot) shot down Callsign", or "Callsign was destroyed" with no killer. Its text is only rebuilt when the set of kills in it changes.
- **Timeline marks:** done. The controls put a copy of `killMark`, `takeOffMark` or `landingMark` in `marksRoot` at each event's place on the timeline, whenever the loaded recording changes.
- **Jumping to kills:** done. `NextKill` and `PreviousKill` (or buttons on `_NextKill` and `_PreviousKill`) seek to 2 seconds before a kill, to see it coming, and never before the trim. They skip kills whose landing point isn't ahead of or behind the current time, so a jump never lands where it already is.
- Events are applied in time order as the clock passes them; going back starts over from the beginning. Tested headless: the label forwards and back, leaving and returning, the kill feed, a mark per kill, and jumps on a 10-minute recording.

## Missiles and bombs

Recorded alongside the aircraft, exported to Tacview, sent in the compact format, and flown on the table.

### How SaccFlight fires them

- `DFUNC_AAM`, `DFUNC_AGM` and `DFUNC_Bomb` keep a pool of inactive copies of their weapon under themselves. A launch reparents one, places it at the launch point and turns it on. Every client runs the launch, like the guns, so every client can record the weapons.
- Each weapon has a `SAV_AAMController`, `SAV_AGMController` or `SAV_BombController`, whose launcher field (`AAMLauncherControl` and so on) leads to the vehicle's `SaccEntity`.
- The flight ends in `Explode()`, which sets the controller's public `Exploding`. The object stays on for the explosion (`ExplosionLifeTime`, 10 s by default) before `MoveBackToPool` turns it off. So the end of the flight is `Exploding`, not the object turning off.
- A bomb (`SAV_BombController`) is a rigidbody falling with gravity and linear drag. Its `FixedUpdate` adds a torque that turns its nose into the airflow and a small drag across the nose (`AirPhysicsStrength`). With the nose following the velocity, that cross drag stays near zero, so gravity and drag describe its fall closely. That's the model the CCIP trajectory predictor (`TrajectoryPredictor`) uses too. A bomb set up as a torpedo levels out and runs straight once it hits the water, which this model doesn't cover.

### Recording

Guided weapons (missiles, AGMs) fly where their seeker takes them, so they're sampled. Unguided bombs fall with gravity and drag, so like bullets they're only recorded where they start and where they end, and the fall in between is worked out.

- **`TV_WeaponRecorder`**, flight-system agnostic, goes on a weapon object. Turning on starts a track, turning off ends it, and a subclass can end it sooner. It names its kind (guided, guided ground attack or a bomb), a display name such as "AIM-9", and the vehicle that launched it.
- **`SaccWeaponRecorder`** ends the track when the controller's `Exploding` turns true. The SaccFlight vehicle recorder's build step adds one to each of its launchers' weapon objects, with the launcher's vehicle filled in. Copies made from the weapon object keep those references. `DFUNC_AAM` weapons are guided, `DFUNC_AGM` ones guided ground attack, and `DFUNC_Bomb` ones bombs. The two guided kinds are recorded the same way; the table only shows them with different models.
- **Guided:** `TV_Recorder` samples them 10 times a second while they fly, plus at launch and at the end, with the floating origin offset removed. The samples are thinned like aircraft frames: the writer keeps only the ones the curve through the others would miss by more than the tolerance, so a missile's hard turns keep the samples they need and its straight runs keep few.
- **Bombs:** the release, taken on the first frame after the bomb turns on so its launch velocity is in: time, position, velocity, the rigidbody's drag, and `Time.fixedDeltaTime`, which VRChat changes with the headset's refresh rate. Then the end time and where it ended. Between them the position is Unity's drag step, `v = (v + g·dt)·(1 − drag·dt)`, solved for any number of steps, as in `TrajectoryPredictor`. A torpedo's run after it hits the water isn't covered.
- A weapon already in flight when a recording starts isn't recorded. Stopping the recording ends the tracks still in flight.
- **Data:** per track the kind, name, launcher slot, start and end times, whether it exploded, and its end position. Guided samples are time, track, position and rotation, in time order. Bombs add the release state.

### Tacview

- The text export has `WEAPONS` (the tracks) and `WSAMPLES` (the samples), before `TRIM` and `END`.
- Each track is an object from launch to its end: `Weapon+Missile` or `Weapon+Bomb`, with its name, and its launcher as `Parent`. One that exploded gets a small explosion where it ended. A bomb's fall is written as steps worked out from the release, like a bullet's.

### Live

The table can show the combat as it happens, for one player at a time, whether they're recording or not, and like a live stream they can go back in it, watch something again, clip it, and go live again.

- **Capturing:** the recorder captures as it records, into arrays of its own. The last recording isn't touched: every array a capture writes to, the recorder's and each bullet source's, is swapped for a second set, and swapped back before anything reads the last recording (a preview, a save of it, a share or an export) or a new recording starts. So a recording that isn't saved stays as it was, bit for bit, and its length still shows on the panels. Live waits while the writer or an export reads the last recording, then starts again by itself. While recording, live watches the recording itself, so nothing is captured twice. When the recording stops while someone watches, the new capture starts with the recording's last Live Buffer Minutes, at the same times, so going back in live goes on working across it. Starting a recording while someone watches gives it a lead-in: the live buffer's last minutes, before 0, so live goes on across it too. Everything that reads the recording as the recording starts at 0: the preview's trim, its length on the panels, saving and sharing (which encode from 0), and the export, which writes the lead-in with a trim at 0, so the converter cuts it off, and isn't called trimmed for it. The recording has room for the lead-in as well as its longest length, and stops at its longest length by time.
- **The buffer:** a live capture keeps **Live Buffer Minutes** (10 by default), with room for half again as much. When that's full, the oldest part goes in one step: the frames, the changes, the bullets and hits, the weapons that ended, and the events, except the last pilot, presence and kill of each vehicle before it, so what each was then is still known. Times stay as they were, so the capture starts later than 0, and everything that reads it starts at its first frame. That's a ring buffer that moves in big steps instead of every frame, because everything else reads the frames in order from the first. Tables load it again then, and whoever is watching an older part that's still there stays at the same time.
- **How far behind:** at the live edge, 2.5 of the recorder's frames, 0.625 s at 4 frames a second, so every frame pair has the frame after it, and the curves are the replay's. Bullets are found 0.2 s after they're fired at most, and weapon samples come 10 times a second, so all of them are there before the clock gets to them.
- **Going back:** pausing, seeking, the kill buttons, -10 and any speed but 100% leave the live edge. The clock then runs like a recording's, as far back as the buffer goes. Playing forward until it reaches the live edge goes live again, at 100%, and so does seeking to within half a second of it. The time shows how far behind it is, and the Live button says Live. At the live edge it says Stop Live.
- **Clips:** in live, the trim handles set a clip instead of the part that plays. Until they're moved, it's the 30 seconds before where you're watching. Save, Save As, Export to Log and Play for Everyone encode the clip from the capture as it goes on (`TV_CompactWriter._StartEncodeLive`), reading as far as it had got when it started; the live capture keeps its oldest part until it's done. The recording panel's Save still saves the last recording. A missile still in the air at the clip's end ends there. A clip exported to the log is named `-clip`.
- **What comes in:** each frame, the player compares the recorder's frame count with its own. Bullets go in their place in the spawn order, which they're nearly in already. A weapon's samples go in a block of their own, which moves to one twice as big when it's full, so a weapon in the air is always one block. Its trail is made again once per captured frame, one trail a rendered frame. The newest trail piece gets longer by the new frame gaps instead of being made again. New pilots, kills and the like get those parts of the player ready again; they're rare.
- **-10 and +10:** in every mode. In the shared replay they seek for everyone, like the timeline.
- **Cost, headless with 16 jets and a gun:** 0.12 ms a frame without new data, and 1.3 ms (95%: 2.0 ms) on a frame with a new captured frame, four times a second, mostly making trails. The capture costs what recording does.
- **Tested headless:** each aircraft is within 0.08 m of where it was 0.6 s before, not recording, recording and after it; tracers, trails, a missile, a bomb, their trails and a kill show; -10 goes back 10 seconds and plays on that far behind; +10 from there goes live; at 200% it catches up and goes live at 100%; a clip saves and exports while the recording before stays unsaved and the same; a full buffer drops its oldest part while someone watching an older part stays there; the recording made meanwhile has every frame, bullet and weapon; the last recording is the same bit for bit after watching, previewing, clipping and dropping; saving the new recording while watching works and live goes on after it; walking away stops the capture. Two players watching at once, and a real dogfight, need the client.

## Same view for everyone

On the shared replay, everything the table shows is the same for everyone who hasn't turned it off, so a player pointing at something sees what the others see.

- **What's shared:** the declutter level and what labels show, label and text opacity, text size, line thickness, trail opacity, scale, the outline and its thickness, fitting the focus slots, the zoom, Follow Height and the focus slots. They're synced on `TV_PlaybackControls` with the playback state, as bits of the same three numbers `TV_Preferences` saves, plus the zoom, the follow mode and the two slots. Until someone changes one, they're the world's defaults.
- **What isn't:** UI sounds, haptics, the icon pack, the tablet's size and the playback speed step, which are about a player's own hands and eyes, not the table.
- **Changing it:** changing a shared setting in the preferences, or the zoom or Follow Height, changes the table's, for everyone, and isn't saved to the player's own. The lock decides who can, as for the playback buttons; anyone else's zoom slider is greyed out, and the preferences say it's locked. A change to the view alone doesn't touch the replay's clock.
- **Opting out:** **Same View for Everyone**, at the top of the preferences, is saved in the player's data. Off, they have their own preferences, zoom and follow mode, as before. The text under it says which it is now.
- **The preview** only shows to one player, so in it the view is the player's own. Coming back to the shared replay, the table's view comes back.
- **Live** is the table's, so things are in the same place on everyone's: it has the table's zoom, Follow Height, focus slots and fitting them. The labels and the other looks are each player's own. The slots' picker leaves out weapons in live, as each client numbers its own capture's weapons, and a weapon slot picked in the replay is empty in live.
- **Tested headless:** zooming and a preference change the table's and not the player's own; a change from someone else applies without seeking the replay; turning it off brings back the player's own zoom and labels, and zooming is then only theirs; live is synced and keeps the table's zoom with the player's own labels, zooming in it changes the table's, someone else opening or closing it does it here too, and the tablet stays where it is. Two players, and the lock refusing a player who can't use the controls, need the client.

## Graph

`TV_Graph` is a window over the whole tablet, opened by its own button, that plots one value over the last few seconds up to the clock's time, a line per aircraft. There's nothing around it to click, so only **Close** closes it.

- **Values:** anything a label shows, worked out the same way at each frame by `TV_Player._GraphValue` (the same motion over the frames a second either side as labels, through `MotionAt`), (KE + PE) / mass in kJ/kg, which is ½v² + gh: the mass cancels out, so it needs nothing recorded and is right while the mass changes, and the advantage, in percent, from -100% to 100% whatever's in view, so 0 is always in the middle. Fuel and HP are NaN where they aren't known, and a line goes straight across a gap.
- **The window:** 256 points a line, on a grid of times a 255th of the span apart, each the value at the last frame before it, and NaN before the recording starts or after it ends. The newest point is the last one at or before the clock's time. The span is 5, 10, 20, 30 seconds, or 1, 2, 5 or 10 minutes, 20 seconds at first, picked with **-** and **+** beside the title. Opening it, picking another value, aircraft or span, or a jump further than the span works them all out, one aircraft a frame. A speed over 1000 m/s is a jump, such as a respawn, and has no point.
- **Moving:** a point's pixel column is its place on the grid, wrapped around the 256 columns. As the clock moves, the points that come into view are worked out, eight a frame at most, into the columns of the ones that went out of view, at whichever end they come in. Live is the same, with its clock: the points it has worked out stay as the capture drops its oldest part. Another recording, or going in or out of live, starts it over.
- **Drawing:** the same way as Udonity's graphs, Udon only writes numbers and a shader draws: the points go in a 256 × 5 float texture, four aircraft to a row of pixels, one in each channel, and the last row's first pixel has how many points there are, the lowest and highest value in view with 5% to spare, and which aircraft are on. Its second has the oldest point's column, and how far past the newest point the clock is, in points, so the lines move smoothly between points. `TV_Graph.shader` draws every line from it in one pass on a `RawImage`, from each pixel's distance to the segments near it, so lines are as wide everywhere and their edges fade over a pixel. Under the lines is a grid: a line at each round time, the first of 0.5, 1, 2, 5, 10, 15, 30 s, 1, 2 or 5 min that gives at most 8 across, which moves with the lines, and at each round value, 1, 2 or 5 times a power of ten, about 6 up. Its lines are a pixel wide and fade over a pixel at any size, from their distance in pixels, and fade out where they'd be under 4 pixels apart. **Grid Opacity** on `TV_Graph.mat` sets how strong they are. It's part of the UI, so it's drawn in its order, under any window over it. The line at 0 is brighter, at **Zero Opacity**, and `TV_Graph` writes a 0 on the left there, as a child of the plot moved by its anchors, unless it's within 7% of the top or bottom, where those numbers are. The texture is sent each frame the clock moves, and the range is worked out four times a second. Each aircraft has its side's colour, the same as its label's border; another aircraft of a side gets the first colour from a palette of 16 that's at least 0.35 from every colour taken, adding up red, green and blue. The colours go to the shader in the last row of the texture, from its third pixel, and the legend and the aircraft list use the same ones. The builder leaves the plot out of the icons and the super-sampled UI material.
- **Picking:** **Values and Aircraft**, left of Close, opens a dropdown over the plot with the values and a tick for each aircraft. Picking a value closes it, ticking aircraft doesn't, and a click beside it closes it. Under the plot, a legend has each ticked aircraft's pilot in its line's colour, or its callsign while nobody flies it, so the plot can be the panel's whole width. The aircraft list has the pilots too, in their colours, with the callsign and type. Both change as pilots do.
- **Time:** the right edge is the clock's time, and under the plot are how long ago its left edge is and "Now". Clicking the chart does nothing.
- **Playback:** at the bottom are the time, a timeline and the table's playback buttons. The buttons send their events to `TV_PlaybackControls`, so they're the same buttons, and are greyed out by the lock with the others. The timeline is the graph's own, set every frame from `_TimelineShare`, and dragging it seeks through `_SeekShare`, so it seeks the shared replay for everyone, as the table's does. The time and the play icon are written ten times a second.
- **Advantage:** **Slot 1** and **Slot 2** are the focus slots' buttons, sending their events to `TV_PlaybackControls`, and the picker opens over the graph. Between them a bar shows `TV_Player._AdvantageBetween` the two, every frame: its left half in slot 1's colour, its right half in slot 2's, both faint, and from the middle to the advantage a fill in the colour of whoever has it, with a white marker at its end. Slot 1 all offensive is the left end, neutral the middle, slot 2 all offensive the right end. Under it, the name of whoever has it and how much, or Neutral, or what to do with an empty slot.
- **Tested headless:** a line per aircraft in the texture, 20 s up to the clock's time; the oldest, middle and newest points are `_GraphValue` at their times; every point between the bottom and the top; (KE + PE) / mass against ½v² + gh from the recorded speed and height; the legend has the pilots and no dash; a second on and back, the window moves and the new points are right; the span steps from 5 s to 10 min; with no aircraft on, the grid rendered with the plot 180, 600 and 1800 pixels tall has its lines at round times and values to half a pixel, and each line as bright summed across it at every size; another value; an aircraft turned off has no line; the graph's timeline follows the clock and dragging it seeks; closed, it stops; in live, its newest point is at live's time. It covers the whole tablet; the first aircraft of a side has the side's colour and another a colour of its own, the same in the shader; the list has callsigns and types; `_AdvantageBetween` is 1 behind and pointing at the other's tail, -1 the other way round, 0 head-on, tail to tail and side by side, -0.5 with the other at the side pointing at it, and 0.83 with it 40° off the nose going away; the advantage graph runs from -110 to 110 with its 0 in the middle; the bar goes to slot 1's end when slot 1 is offensive, and with empty slots both say None and there's no bar; vertical speed through 0 has its 0 where the line at 0 is, and none when 0 isn't in view; the line at 0 is brighter than the grid; a label says 0% (Neutral) over a bar as long as that, on its line.

## Slot label

`TV_SlotLabel` shows the table's label for the aircraft in a focus slot on a label of its own (`Tacview Slot Label.prefab`, which `TV_TableBuilder.BuildSlotLabel` makes with the table's `MakeLabel`).

- **The same label:** `TV_Player._WriteSlotLabel` puts the lines together with the code that writes the table's labels, then lays out the panel, colours the text and sets the panel's outline and bars the same way, with the material the table's panels share. So the lines, Labels Right, Label Text on the Left, the opacities, Text Matches Outline and the health and fuel bars are the table's.
- **Slots:** **Slot** is a `TV_FocusSlot`, Slot 1 or Slot 2. A weapon in the slot, an empty slot, an aircraft that isn't there at this time, nothing loaded or no label lines hide it.
- **Cost:** it asks the table 30 times a second for the slot's aircraft, the frame pair labels are written for and a revision that goes up whenever the preferences, the sides' colours or a load change what labels say or look like. It only writes the label when one of those changed.
- **Its own size:** it doesn't follow the text size or aircraft scale preferences, and doesn't face the viewer, so it stays where the world creator puts it.
- **Tested headless:** with slot 1 on an aircraft, its text, text colour, panel size and outline are the table's label's for that aircraft; moved to another aircraft, it follows; with a weapon or nothing in the slot, it hides.

## Focus slots

Like Tacview's two slots: each holds an aircraft or a weapon, and zoomed in, the table's middle follows them instead of all the aircraft.

- **What's in one:** `TV_Player.GetSlot` and `SetSlots` take an aircraft's index, `_WEAPON_TARGET` plus a weapon's track, or `_NO_TARGET`. One that isn't in the loaded recording counts as empty, so a slot keeps its aircraft across recordings from the same world.
- **The middle:** with one slot full, it's that one; with two, the point between them. A weapon is where it was launched before its launch and where it ended after, so the view holds still around its flight. Follow Height keeps the lower of the two above the table. The rest is as without slots: the middle only goes as far as the zoom lets it, and it eases into place as it plays.
- **Fitting:** with both full and **Zoom to Fit** on, the zoom fits both every frame, so the further of the two is at the edge of the part of the view that doesn't fade, with 30% to spare; with one or none, it fits the moving aircraft. See the zoom above. The zoom slider stays where it is, as it's relative to the fit. The setting is part of the table's view, and off at first.
- **Picking:** each slot's button says what's in it, and opens a window over the controls with a row for **None**, each aircraft with its pilot and callsign, and each weapon in the air at the clock's time, with who launched it. There are 40 rows, one `_Pick` event each, so with more than 39 things to pick, the last are left out. Each row has a strip in its side's colour, and what's in the slot now is in bold.
- **Shared:** in the table's view the slots are synced like the zoom, and anyone who can't change it has them greyed out. In the preview and live, and with **Same View for Everyone** off, they're the player's own.
- **Tested headless:** on a 20-minute recording zoomed in to 3000%, the aircraft in slot 1, and the middle of two, are within a metre of the table's middle at every frame looked at; fitting two aircraft 12.8 km apart zooms to 1201%, with the further one at 62% of the radius, and leaves the slider where it was; six jets breathing apart and together over a minute stay fitted every frame for 80 s, within 0.2% for the ring and 0.11% for two slots, with the zoom changing every frame and laid out again only 6 times. Fitting the moving aircraft costs about 1.1 µs of Udon per moving aircraft each frame: 273 µs on the 242 vehicles of dcs_types, 102 to 134 µs on the 125 of dcs_units; a bomb in slot 1 stays in the middle as it falls; the picker lists the aircraft, picking one puts it in the slot and the button says so, and None empties it.

## Recordings from other games

An ACMI file from any game converts to a `.jstc` file (see the README). The table needs nothing for it but one thing: a fight much bigger than the map, which another game's often is, makes the map smaller on the table when it loads. It looks at 32 frames, and if 95% of the aircraft there aren't within six times the map's size, the scale grows until they're within the map. A DCS fight about 13 times the map's size was all on the table at 100% in the headless test. A recording from a VRChat world doesn't change.

## Compact format

- After the events: the track count, then per track its kind, launcher, start and length in hundredths of a second, whether it exploded, its end position and its name. A guided weapon then has its kept samples, thinned the same way as aircraft frames: times in hundredths, positions in whole metres, yaw, pitch and roll in 1/512 turns. A bomb has its release time, position in metres and velocity in dm/s, its drag in 1e-5 and the fixed timestep in µs. "Layout" below has the details.
- Trimming keeps the tracks that overlap the range, cut to it.

### Table

- Optional `missileModel` and `bombModel` prefabs on the player, at their real size. A guided weapon moves along its samples on the same curve as the aircraft; a bomb along its worked-out fall, nose along its velocity. A weapon is shown from launch to its end, and an exploded one gets a small explosion.

### Built

All of the above is built and tested headless:

- **Recording:** a missile flown by hand and a bomb dropped with Unity's physics. Gravity and drag put the bomb within 0.001 m of where physics did after a 407 m fall over 2.3 s, with the release taken on a physics step. Taken in `Update` before that, it was 0.3 m off. The converter's tests also check the closed form against Unity's step loop, to within 5 cm after 10 s, for drags of 0, 0.1 and 2 and both 50 and 90 Hz.
- **Tacview:** text exports, and the converter on the harness's own log, with the trimmed export starting a bomb partway through its fall.
- **Compact:** a 10 s missile weaving 25 g turns, sampled 10 times a second, and a bomb add 269 bytes, and the missile comes back within 1.8 m and 2.1°. The C# and Udon readers decode the same bytes to the same samples.
- **Table:** a missile between its samples, a bomb on its fall nose first, and an exploded weapon's burst.
- **SaccFlight:** the build step's lookup finds each test vehicle's AAM and AGM (guided) and bomb as scene objects. The step itself wasn't run in the open editor, since it adds components to the scene.
- **Unity 6:** a rigidbody's `velocity` and `drag` are `linearVelocity` and `linearDamping` there, and Udon only has the new names, so `TV_WeaponRecorder` picks by `UNITY_6000_0_OR_NEWER`.

### Still to check

- A real SaccFlight launch and hit in the client: the end at `Exploding`, the launcher, and how far a real bomb lands from its worked-out fall, given the cross drag the model leaves out.
- How many samples a real dogfight's missiles keep after thinning.
- A torpedo's run after it hits the water isn't covered.

## Controls and the lock

Modelled on ProTV's controls lock:

- **Unlocked:** anyone can use the controls. Using one takes ownership of `TV_PlaybackControls`, then syncs the new state.
- **Locked:** only the instance owner and an allow list set by the world creator can use them, or unlock them. The master can too while there's no instance owner there, as in public and group instances, so it's never locked for good. When the instance owner comes back, the master can't any more. Everyone else's buttons are greyed out.
- **Synced state:** playing or paused, speed, the lock, and the recording time at a network timestamp. Each client works out the current time from that, so there's no stream of updates.
- **Which recording:** the shared recording, sent by whoever played it for everyone. The local preview has its own, unsynced controls.

Built so far (`TV_PlaybackControls`, manual sync):

- **Synced:** shown or hidden, a load counter (each Show makes everyone load the latest recording), playing, speed, the lock, and the recording time at a `Networking.GetServerTimeInMilliseconds` timestamp. Each action takes ownership, then serializes once.
- **Drift:** while playing, a `VRCTween.DelayedCall` tick four times a second updates the time text and checks that the player is within 0.25 s of the synced clock, and seeks if it isn't. The timeline slides along with `VRCTween.TweenValue`. That tween fires the slider's On Value Changed, so the controls ignore a value that matches where the tween should be from its own progress. Each tick restarts the tween from the player's time, so the slider catches up after a hitch.
- **The end:** a replay that ran to the end stops there. The next action settles that first, so scrubbing back afterwards doesn't start it playing again, and Play starts over.
- **Lock:** `OnOwnershipRequest` refuses everyone else while locked, so a locked state can't be taken over.
- **UI:** optional timeline slider, time and speed texts, locked and unlocked indicators, and a list of selectables greyed out for players who can't use the controls. Buttons call `_TogglePlay`, `_Restart`, `_Faster`, `_Slower`, `_ToggleShown` and `_ToggleLock`; the timeline calls `_OnTimelineChanged`. No prefab yet.
- **Preview:** `OpenPreview` (or a button on `_TogglePreview`) loads the local player's last recording at normal speed, paused at the start. Play, pause, seek and speed then drive the player directly, sync nothing, and work while the controls are locked. There's no drift check. Synced changes from others are kept but not applied until `ClosePreview`, which reloads the shared replay at the synced time. The preview button can only be clicked once there's a finished recording. `TV_Recorder` tells the controls when a recording starts or stops: starting one closes the preview, since it writes over the arrays the preview reads.
- **Live:** `OpenLive` (or a button on `_ToggleLive`) makes the table live for everyone at it, and `CloseLive` goes back to the shared replay; both need the controls, like Play. Only that is synced, as one bool, `_syncedLive`, and each client shows what its own recorder captures, which is the same world. Late joiners get it with the rest of the state, and someone walking up to the table catches up to it. It stays when the owner leaves, as the rest does. The preview is local and goes in front of it; closing the preview goes back to live. The playback buttons work on it without syncing, each player's own, and the lock works as it does for the shared replay. `GoLive`, `SkipBack` and `SkipForward` do what the buttons do.
- **Trim:** in the preview, two handles on one bar, each its own slider on `_OnTrimChanged` (or `SetTrim`) set the part to keep, at least a second long. A handle pushes against the other one and never past it. `TV_Player` keeps playback, seeks and the timeline tween inside the trim, and Play from the trim end starts at the trim start. The trim handles and a "Keeping m:ss" text show only in the preview. Loading a recording resets the trim, so closing the preview plays the whole shared replay. Nothing is re-encoded: sharing, exporting and saving will read the trim times.
- **Export:** a button on `_ExportToLog` (or `ExportToLog`) exports the preview's trimmed recording at full rate, or else your new recording that isn't saved yet, whole, or else the shared recording as it was sent. That's the same order Save uses, so a recording can go to the log without opening the preview. It only writes this client's log, so it works for anyone, locked or not. Stopping a recording doesn't export it any more; saving your own new one does.
- **Progress:** `ProgressStage` and `Progress` say what's in progress here and how far it's got: getting a share ready, sending it, receiving one, loading one, or exporting. An optional progress bar, root object and label follow them ten times a second while something is in progress. Underneath, `TV_CompactWriter.Progress`, `TV_CompactReader.Progress`, `TV_Recorder.ExportProgress` and `TV_SharedRecording`'s `SendProgress`, `ReceiveProgress` and `DecodeProgress` each go from 0 to 1.
- **Sending progress** counts chunks the client confirms with `OnPostSerialization`. Chunks go out one after another, each sending the next once it's confirmed, so a share doesn't clog the network by itself. Before each serialization, a chunk waits while `Networking.IsClogged`, checking twice a second. One whose serialization failed tries again a second later, after the same wait. ClientSim doesn't serialize manual sync, so the headless tests stand in for the confirmations.

## Compact format

Sending, saving and exporting a recording all use the compact format. The export text averages about 8 bytes per number, which is far too big to send or save. Udon has no deflate or other compressor, so the format compresses itself:

1. **Quantize:** positions to whole metres, rotation to yaw, pitch and roll in 1/512 turns (0.7°, too small to see on the table), speed to 2 m/s. On a 1:2000 table a metre is half a millimetre.
2. **Drop frames the player can rebuild:** keep a frame only when the Hermite curve through the kept frames would miss it by more than 2 m or 2°. Each vehicle keeps its own frames, with the gaps between them stored as small numbers.
3. **Predict:** store each value's difference from a guess made from the values before it: a straight line by time for rotations and speed, and for positions the last one moved along the nose at the recorded speed, plus how fast the last guess was off.
4. **Entropy-code** the differences with a range coder. Compression.md has the measurements behind each step.

The reference implementation is `Compact` and `CompactCoding` in the converter. `TV_CompactWriter` (a singleton next to the recorder) and `TV_CompactReader` follow it in Udon:

- **API:** `StartEncode(trimStart, trimEnd, listener, doneEvent)` and `StartDecode(data, listener, doneEvent)` work over several frames at about 2 ms a frame, then send the listener its event; `Encoded` and `HasRecording` give the result. `Encode` and `Decode` do it in one go, for small recordings and tests. The reader's arrays are laid out like the recorder's read API, indexed `[frame * VehicleCount + vehicle]`.
- **Cost, headless on Unity 6, the harness's 10-minute dogfight of 4 jets:** 9.0 KB. Encoding takes about 690 to 950 ms of Udon in all, spread over 2.5 s of frames; decoding about 350 to 580 ms, over 1.4 s, from run to run.
- **Bullets:** the writer's `bulletDetail` field (or its `BulletDetail` property) picks bursts, the default, or every recorded bullet. See "Bursts" below.
- **Checked:** the Udon round trip stays within 2.37 m and 2.45° on the dogfight. The Udon reader rebuilds the C# writer's files exactly as the C# reader does: 0 mm apart on every frame, weapon sample, bullet and hit of the harness's own 13-frame recording, and the C# reader rebuilds the Udon writer's 2,400-frame dogfight as the Udon reader does (0 mm and 0.08° apart). The sliced and one-go versions give the same bytes and frames.
- **Bullets and hits** are checked with ones put into a gunless bullet source by hand, including a repeat, since the harness has no guns.
- **Recording while encoding:** the recorder won't start a new recording while the writer is encoding, so it never writes over the arrays the writer reads.

### Cost

Nothing runs for a player who isn't using it:

- **The recorder** turns its own behaviour off until a recording or an export, which unregisters its Update, FixedUpdate and PostLateUpdate in Udon. Its frame arrays, 6 MB for 16 aircraft and 30 minutes, are made when the first recording starts.
- **Guns:** the bullet markers' sub-emitters have an emit probability of 0 outside a recording, and a hit relay returns at once.
- **The table** only does anything while the local player is in its `TV_TableZone`, a sphere one and a half times the table's View Radius, which `TV_PlaybackControls` sizes on Start, so the table is on before they reach what it shows. Walking away turns off the UI, hides and pauses the replay, and stops every timer. Synced state and a share's bytes still arrive, but a share isn't put together or decoded, and a list isn't refreshed, until the player is back, when the replay catches up with the synced clock. What they started themselves, such as a share, a save or an export, still finishes. A trigger can miss an exit, such as when getting into a station inside it, so while the table is on it also checks the player's distance every second. That check doesn't use the collider. Without a zone, the table always runs.
- **What's left:** two calls when a SaccFlight weapon turns on or off, one check per bullet the pilot hits something with, and one more extension in SaccFlight's own events. Synced arrays still use the network.

Recording 16 vehicles costs about 570 µs four times a second, and about 2.4 µs a frame otherwise (headless, Unity 6). Encoding runs in slices of 2 ms. Over 8 runs, on a gunfight of 4 jets stored as bursts, the median slice took 2.1 ms, 99% of each run's slices took at most 2.6 to 4.1 ms, and the longest took 7.5 ms. Garbage collection and other load on the machine can stretch any slice.

Decoding starts within 0.3 ms for 4 jets and 0.6 ms for 16, then runs in slices of 2 ms, 99% of them usually under 2.8 ms, also with 61 missiles and 400 events. The checksum of 72,000 bytes adds about 10 slices to a read and 10 to 30 to a write. After a load, the tracers get ready over the next frames, 1 ms at a time: 8 frames for 2,750 bullets in 82 bursts, 51 for 1,000 bullets from each of 8 guns, and 75 for 8,000 in bursts that overlap 8 at a time. The replay already plays meanwhile, without tracers. Missiles from your own recording are grouped in the same slices, 22 frames for 61 missiles with 13,200 samples, and show once that's done. Explosions are made when the replay first gets to them, so 200 kills add about 1 ms to a load.

Playing 16 aircraft with 200 kills and 101 weapons in the recording takes 100 to 260 µs a frame at 90 fps, by how busy the machine is, and under half of what it took before kills and weapons had cursors. Only the kills and weapons near the clock cost anything. The prefab's models and explosions use `TV_Fade.shader`, which takes its colour per instance, so fading ones are still drawn together, and models draw before the labels. The Frame Debugger showed 7 draws for 10 aircraft, 5 missiles and 5 explosions with labels, against 24 before. Your own table models batch the same way with that shader, or any with GPU instancing and an instanced fade colour.

With everything the preferences show at first, 16 aircraft, 101 weapons and 400 events, old and new code run in turn on a loaded machine, two runs each:

| Mean of the player's Update or seek | Before | Now |
| --- | --- | --- |
| A seek anywhere | 3.4 and 4.7 ms | 1.3 and 0.7 ms |
| Dragging forward, a frame | 3.2 and 2.6 ms | 1.1 and 0.6 ms |
| Dragging back, a frame | 3.8 and 3.0 ms | 1.0 and 0.7 ms |
| The median playing frame | 226 to 444 µs | 161 to 303 µs |

A seek used to build every weapon trail it showed, about 0.25 ms each. Now they come one a frame. After a seek of more than a second, the trails wait 0.15 s, so dragging the timeline doesn't build pieces it's already past. Going back undoes the pilots and deaths in between instead of starting over, and Trail Opacity off builds no trails. TextMeshPro takes 0.3 to 1 ms to lay out a label, on top of these, so at most 30 are rewritten a second while playing. What's shown after 400 random seeks and plays is the same as before.

Allocating the frame arrays for 16 aircraft and 30 minutes takes 0.7 ms. The first recording of a session took about 50 ms in the editor, and the first load about 60 ms, nearly all of it the one-off cost Udon has for the first call of each extern in a session. It isn't measured in the client. It used to freeze for 480 ms to gather every bullet, and for 12 to 17 ms to write each part of a vehicle's frames. The bytes are the same.

### Bursts

A gunfight's bullets and hits are about half its size, and on the table they only show as tracers. So instead of bullets, the compact format can store when each gun fired: a burst's start and length, how many recorded bullets it had, how long they lived, and where the gun aimed. Readers make the bullets up from that and the vehicle's flight, so `TV_Player` draws them like any others.

- **The recorder still keeps every bullet.** The bursts come from them while encoding, so the preview of your own recording and the text export have the real ones. A compact recording can't give them back.
- **No gun settings:** each gun's place on the vehicle, its direction, speed, spread, gravity and lifetime come from its bullets, relative to the vehicle's position, rotation and velocity at the moment it fired. So an angled gun, wing guns and a gun on the ground need nothing. A bullet source knows its vehicle from the `TV_VehicleRecorder` above it, and which of its guns fired.
- **Turrets:** the aim is stored at 1 to 33 evenly spaced moments of a burst, the fewest that follow the shots (least squares). A fixed gun has one. A burst's shots are split where a gun paused for over a second.
- **What's lost:** which bullet hit what, the hits, and the exact moment of each bullet. They're spread evenly over the burst with the gun's spread, and all live as long as the burst's average, so a burst into the ground still ends there.
- **Size, the converter's writer on simulated 10-minute gunfights:** 4 jets with 82 bursts, 30.2 to 15.3 KB; 16 jets with 318 bursts, 127.1 to 62.8 KB. Bullets come back pointing 0.5° off at the median and 1.3° to 1.7° at the 95th percentile, and 45 ms and 160 ms off in time, because the recorder keeps a random one in four.
- **Tested headless:** a tilted gun and a sweeping turret on a jet of the dogfight, 212 bullets in five bursts, with one found twice. All come back, spawning within 1 ms and 1.4 m of where they did. The sliced and one-go versions give the same bytes and bullets, trimming a decoded recording cuts its bursts, and a cut off file doesn't read. The C# reader makes the same bullets from the Udon writer's bytes, within 2.2 mm.
- **Not tested:** a real gun in the client.

### Health and fuel

Each vehicle's health and how full its tank is, in whole percent, on every frame. Anything above nothing is at least 1%, so a plane on its last bit of health doesn't look dead. They're NaN where the recorder doesn't know them. The recorder and the reader have them as `Healths` and `Fuels`, next to the positions, and what a full tank weighs as `VehicleFullFuels`. Only the changes are stored, and shared and saved recordings look at the fuel every 10 seconds, since it changes slowly, or at once when it jumps by 5%, like refuelling, runs out, or becomes known or unknown. The full log export has every change of 0.1%.

- **Size:** the harness's 10-minute dogfight of 4 jets, with each tank burned in about 6 minutes at a rate that changes, refuelled when empty, and a hit every 40 s or so, goes from 9,017 to 9,246 bytes.
- **Tacview** gets `Health`, and `FuelWeight` for a vehicle with **Full Fuel Kilograms** set, since ACMI has no fuel fraction.
- **The table's labels** show the fuel, as `_fuels` at the frame before the clock, in pounds or percent, and the health from `_healths` in percent.
- **Tested headless:** health within half a percent and fuel as the rule above says, unknown where they were, sliced, and trimmed after decoding. The C# and Udon readers read each other's files the same.

### The recorded point

A vehicle's position is recorded at its centre of mass, which it turns around, and its rotation from its tracked transform. A point away from the centre swings as it rolls: the SF-1's mesh pivot, between its wheels, is 1.75 m from its centre of mass, so a roll of 180 degrees a second adds up to 4.7 m/s sideways (worked out, not measured).

- **Where:** `TV_VehicleRecorder.Centre`: the **Centre** field, else the flight system's centre of mass (`FindCentre`, SaccFlight's `SaccEntity.CenterOfMass`), else the tracked transform.
- **The offset** from the tracked transform's pivot, along its axes, goes in the recording, so the table can put the model's pivot where it belongs. It's measured on build, since SaccFlight moves a vehicle's root to its centre of mass when it starts, after which a tracked root has no offset. A vehicle registered later is measured then.
- **On the table** the model is drawn that far from the recorded point. Lines, trails, labels and the explosion are at the point itself.
- **In Tacview** aircraft are at their centre of mass. Nothing else changes.
- **Tested headless:** recorded positions and offsets for a centre away from the pivot, also when the root moves to it after the build; models within a centimetre on and between frames; offsets to a centimetre, also after trimming, and between the C# and Udon readers.

### Layout

Every value is predicted from the ones before it, and the differences are coded with a range coder. See Compression.md for why. The version is 1; readers refuse any other. The unreleased versions before the first release aren't read any more.

The last 4 bytes are a checksum, lowest first, over everything before them. `TV_Checksum` and `Compact.Checksum` take 8 bytes at a time, then the bytes left over and the length. Readers check it before anything after the header, and refuse a recording that doesn't match.

**The header** is one bit stream, filled from each byte's lowest bit, so a saved recording can be listed without decoding it:

- **uint:** 7 bits at a time from the lowest, each group followed by a bit that's 1 if more groups follow.
- **int:** zigzagged (`(v << 1) ^ (v >> 31)`) into 32 bits without a sign, then a uint.
- **text:** a uint first: 0 is empty, 1 is a new one, which follows as a uint byte count and the UTF-8 bytes, 8 bits each, and 2 and up is the number, less 2, of one there's been already, in the header or the values.

In order: `JSTC` as 4 bytes, then the version and the bullet detail (0 for every bullet, 1 for bursts) as uints. Reference latitude and longitude as ints in 1e-7 degrees, sea level as an int in millimetres. The start time as uint Unix seconds and uint milliseconds. The length in hundredths of a second. Gravity as 3 ints in mm/s². The display name of the player who recorded it. The vehicle count, then per vehicle 5 texts: type, object type, colour, callsign, and the pilot at the first frame. Then what its full tank weighs in kg as a uint, and the recorded point's offset from the model's pivot as 3 ints in centimetres.

**The values** start at the next whole byte. Each is an int with a context, one of 55, that says what it is. They're coded with LZMA's binary range coder (11-bit probabilities, shift 5), with separate statistics per context. A value `v` is zigzagged to `u`, and `n` is the bit length of `u` (0 for 0).

`n` is one symbol from an adaptive frequency table per context: 33 counts starting at 1, each use adds 24, and all are halved, rounding up, once the total passes 65,536. For contexts 0 to 9, the counts and probabilities for bit lengths 0 to 12 start from `_trainedFrequencies` and `_trainedBits` instead. Then the two bits under `u`'s leading one, each with its own adaptive probability per context and `n`. Then the rest of `u`'s bits, plain, in groups of up to 16, top group first. The stream ends with 5 flush bytes.

The predictions are all in integers, so the writer and reader agree exactly. "By time" is a straight line through the two values before at their times, rounded halves away from zero; "linear" is `2 * previous - the one before`; "delta" is the value before. The first value of each predicts from 0, the second from the first.

In order, with each field's prediction:

1. The frame count, then the frame times in hundredths of a second, linear.
2. Per vehicle, a track. Its kept rotations first: their count, the gaps between them (the first frame's index, then each one minus the last kept minus 1), then yaw, pitch and roll in 1/512 turns, each unwrapped to within half a turn of the frame before, by time; the reader's rotation is `Quaternion.Euler(pitch, yaw, roll)` in those steps. Then its kept positions, on frames of their own: their count and gaps, speed in 2 m/s by time, then x, y and z in metres. A position's guess is the last kept position, moved along the average of the two noses at their speeds for the time between them (`CompactCoding.NoseStep`, with a 129-entry quarter-sine table in 1/16384 so it's exact), plus the last guess's error without this part, times the two gaps' ratio, rounded halves away from zero, from the third kept position on. The nose at a kept position is on a line by time between the yaw and pitch of the kept rotations on either side, rounded halves away from zero. After all the tracks, per vehicle its health and then its fuel: the count of changes, then per change the frames since the last one (minus the gap before it), and the percent minus the last one. -1 is unknown, which is how each starts.
3. Bullets, sorted by sample time and then age, without repeats: the count, then sample time in ms (delta), age at the sample in hundredths of a second (minus the bullet before's if they share a sample), lifetime from spawn in hundredths (delta), position x, y, z in 2 m on the line through the two bullets before when all three share a sample (else delta), velocity in 4 m/s (delta) and gravity scale in thousandths (delta).
4. Hits, sorted by time: the count, then time in twentieths of a second (delta), position in 4 m (delta), then each radius in metres.
   With bursts, these are in place of 3 and 4:

   - The gun count, then per gun its vehicle (or -1 for one in the world's axes), place in decimetres (x, y, z), speed in m/s, spread in 1/1000 rad and gravity scale in thousandths.
   - The burst count, then per burst by start time: its start in hundredths of a second minus the last one's, length in hundredths, gun, bullet count, life in hundredths minus the same gun's last, and a code for how many aims follow (0 for 1, else 2^(code-1) + 1, up to 6). Each aim is yaw and pitch in 1/2048 turns, relative to the vehicle, minus the gun's last aim.
5. Events, sorted by time: the count, then per event the time in hundredths minus the last event's, kind, vehicle, other vehicle and text (numbered as in the header, and a new one is its byte count, then its bytes, as values).
6. Weapons: the count, then per track its kind, launcher, start and length in hundredths, whether it exploded, its end in metres, and its name. A bomb then has its release time in hundredths, position in metres, velocity in dm/s, drag in 1e-5 and fixed timestep in µs. A guided weapon has its sample count and sample times (linear), then a track like a vehicle's without speed, with positions by time.

Reading rebuilds every vehicle on all frames, exactly as `TV_Player` plays a frame pair: a Hermite curve with Catmull-Rom tangents from the kept frames on either side, and a slerp between rotations. Speed is a straight line. Frames before the first kept frame or after the last hold.

Writing picks the kept frames in two passes. A greedy pass skips ahead as far as it can, at most 32 frames, with tangents guessed from the recorded neighbours. Then every frame is rebuilt from the kept ones as a reader would, and any frame more than 2 m or 2° from its quantized value is kept, until none is. Last, kept frames that turn out not to be needed are taken out. Rotations and positions are each picked with only their own tolerance. So the tolerance holds exactly, against the quantized frames; quantizing adds up to 0.87 m and about 0.35° more.

**Units.** Size only matters for what goes through Udon sync, which is everything in this format, so each field is as coarse as it can be without showing:

- **Frame times** are in hundredths of a second, at most 5 ms off, so up to 1.25 m at 250 m/s.
- **Bullets** have no IDs. The ID is the particle's random seed, and it was only there to drop the same bullet found twice at the edge of a check. The writer drops those itself: a bullet with the same ID as one sampled in the 2 seconds before, spawned within a second of it. Sample times stay in milliseconds, since bullets found in the same check share them, so they're nearly free. Ages and lifetimes are in hundredths, positions in 2 m and velocities in 4 m/s; a gun's spread is several m/s anyway.
- **Hits** are in twentieths of a second and 4 m. Their radii are 10 m or more.
- **Event times** are in hundredths of a second, as fine as Tacview shows.

A trimmed recording keeps the frames from the last one at or before the trim start to the first one at or after its end, and its times start at the first kept frame. The start time moves by the same amount. Each vehicle's pilot is the pilot at that frame. A vehicle that's left gets a Left event at 0, and one still destroyed keeps its Destroyed event at its negative time, so it stays hidden until it respawns. Bullets alive in the range and the hits and events in it are kept.

Events are stored as they are. A death is only the Destroyed event: the explosion and the fade-out are worked out from it on playback, so they cost nothing to store.

- Bit-packing matches what deflate or LZMA gets from the same differences (within 10%), so VRChat's own compression adds little on top. The format's size is known before saving, which matters because the limit counts VRChat's compressed size and Udon can't predict that.
- The coarser rotation steps save 12%. They saved 23% with every frame kept, but dropping frames already removes most of the smooth rotation they shrink.
- These are simulated flights. A real dogfight has since been measured, and the tolerances stayed: see "Real network noise" in Compression.md.
- Bullets: the recorder already keeps every Nth one. See "Units" for how they're quantized.

Choosing the frames to drop at encode time turned out cheap enough once it's sliced, so the recorder doesn't do it as it captures.

## Saved recordings

Saving is its own flow on the table, separate from sharing and exporting. It's for keeping a recording past the session.

### Persistence

From [VRChat's persistence docs](https://creators.vrchat.com/worlds/udon/persistence/):

- Each world gets 100 KB of player data and a separate 100 KB of player object data per player, so 200 KB in all. HappyRobot's calculator puts each limit at 100,000 bytes, so the budget check uses that.
- Player objects persist the synced variables of their persistent behaviours, so recordings are a synced `byte[]` on a behaviour in the player object, and player data only has the preferences. Like every synced array, it starts as an empty array, never null, or it fails to sync. The limit counts VRChat's compressed size, and a save that would go over it fails with a logged error.
- Setting any player data key sends the player's whole player data to everyone in the instance, which is why recordings aren't there: saving a preference would send them all again. Saving a recording sends the player object's array instead.
- Player object data is readable by everyone in the instance, so a late joiner receives the recorder's saved recordings without a separate download.
- Only the local player can write their own data, so whoever recorded the session saves it. It has to be saved before they leave, since `OnPlayerLeft` is too late.
- `GetPlayerObjectStorageUsage` and `OnPlayerObjectStorageWarning` show how close a player is to the limit.

### Storage budget

Player object data is shared with everything else the world saves there, so the world creator sets how much of it recordings may use:

- **`maxPlayerObjectBytes`** on the component that saves recordings, 50,000 bytes by default. A build check fails if it's above 100,000 bytes.
- Recordings are saved only while the whole list fits in the budget. The format's size is known before saving, so the check needs no round trip to VRChat.
- When a recording doesn't fit, the save panel shows its size and the space left, and offers to trim it or to overwrite older recordings.

At about 27 KB per 10 minutes of 4 jets, 50 KB holds about 18 minutes of flying, and 100,000 bytes about 37 minutes.

### Trimming

Players trim a recording in the preview before sharing or saving it, and can trim a saved one later to free space:

- The timeline gets start and end handles. Playback stays inside them, and the save panel shows the trimmed size as the handles move.
- Encoding a trimmed recording, to share, save or export it, keeps the frames, bullets, hits and events between the handles, and moves their times so the recording starts at 0. The REF start time moves by the same amount, so the Tacview export still has the right time of day.
- Trimming a saved recording decodes it, trims it and encodes it again, and saving over the old one takes it out of the list and adds the new one at the end. Frames already dropped stay dropped, so the tolerances don't add up.
- The encoder starts each vehicle's predictions over at the new start, so it writes the trimmed frames as they are and doesn't need the cut-off part.
- Each vehicle's state at the new start (pilot, alive or destroyed, present or left) is written as events at time 0, so the trimmed recording still begins in the right state.
- Players can only trim recordings in their own storage, since only they can write their player object. To trim someone else's, save a copy first.
- Trimming isn't synced. Others see the trimmed recording once it's shared, or once it's saved, through the player object.

### Saving someone else's recording

Any player can copy a recording into their own storage:

- Everyone can read everyone's player object data, so a copy is the other player's bytes written into your own list. Nothing is decoded or re-encoded, so a copy costs exactly what the original does.
- A shared recording counts too. Everyone received its bytes, so anyone can save it without the sender.
- The copy has to fit in your own budget; if it doesn't, the save panel offers to trim it or to overwrite your older recordings, as for your own.
- It works only while the other player is in the instance, because their player object leaves with them.
- Each saved recording keeps the name of the player who recorded it, so a copy still says whose it was.

### Built

`TV_SavedRecordings`, with a `TV_CompactReader` on the same object, and a `TV_RecordingStore` in the player object prefab:

- **A named list, not slots:** the store holds one array: `JSTL`, a version byte, then for each recording its name's UTF-8 byte count as 1 byte, the name (at most 32 characters), its length as 4 bytes, and its compact bytes. It's the store's one synced array. The header has who recorded each recording, when, and how long it is, so the list reads each header in place (`PeekAt`) and decodes nothing. The list shows the newest first.
- **Damage:** an entry that doesn't fit in its list ends it. The recordings before it still show, and the next save goes over what's after it. A list from a newer version isn't read or written over. At most 200 recordings are listed, the newest.
- **Finding the player object store:** nothing searches the player objects. Every player's copy of the `TV_RecordingStore` keeps the scene copy's VRRefAssist reference to `TV_SavedRecordings`, and registers itself once its owner's data has loaded. A player leaving takes their entry with them. This is how JetSim-FloatingOrigin's player stations reach the manager.
- **The prefab:** building adds `Tacview Player Object` to a scene that saves recordings and has no `TV_RecordingStore`, before field automation, which gives the store its reference.
- **Budget:** `maxPlayerObjectBytes` (50,000), counting the store's array, with 9 bytes of bookkeeping for the first recording and 4 for each after, plus their names. A recording that doesn't fit isn't written, and the status says how big it is and the most room left.
- **Saving** takes what's on the table, through the controls' table encode, which sharing and exporting use too. Without a preview, a new recording that isn't saved yet comes first, encoded whole; `_SaveAsOther` in the Save As window saves the shared one instead. Otherwise your own preview is encoded at its trim; a saved one in the preview is used as it is if it isn't trimmed, or encoded from its reader if it is; the shared recording is used as it was sent.
- **Loading** a recording, yours or anyone's, decodes it and opens it in the preview. From there it can be trimmed, played for everyone, exported (with `-saved`), or saved again. A new recording doesn't close a saved preview, since it doesn't read the recorder's arrays.
- **Save and Save As,** like an image editor: Save writes over your recording the preview was loaded from, without asking. Anything else on the table goes to Save As, which asks for a name, suggesting the loaded one's or one made from the date, and asks before replacing a recording of yours with the same name, ignoring case. Copying another player's recording keeps its name, with a number after it if you have one called that.
- **Details:** the selected recording's name, recorder, start, length and size come from the list straight away. Its aircraft, kills and every pilot who flew in it (each vehicle's pilot at the start, and each pilot event) come a few frames later from a second reader that decodes it, so the preview's reader is left alone.
- **Writing over a recording:** `TV_CompactWriter.StartEncodeDecoded` encodes a decoded recording: each vehicle keeps the frames the reader kept, and the check pass adds only frames the cut moved past the tolerance, near the new ends.
- **Deleting** asks first too, naming the recording. Without a confirmation window in the scene, deleting and replacing go ahead straight away; without a Save As window, Save As uses a name made from the date.
- **Copying** adds another player's recording to your list, byte for byte, so it costs what the original does.
- **Writes:** an empty list is an empty array. The store waits while the network is clogged before it serializes, and tries again a second after a failed serialization, like the chunks. Nothing is written before the local player's data has loaded.
- **Build checks:** the budget from 0 to 100,000 bytes, at most one store, in a `VRCPlayerObject` with a `VRCEnablePersistence` on its own object, the controls set, and a store present if there's a budget.
- **Tested headless in ClientSim,** with a budget that holds two: the 10-minute recording of 4 jets saves byte for byte, a second copy goes after it, and a third is refused. The list reads who recorded each and how long it is. Loading, replacing with a trimmed version, deleting, copying, saving the shared recording, and playing an untrimmed saved one for everyone without encoding all work. Trimming the saved one to 1 to 3 minutes gives 3.0 KB; it keeps 355 frames where the recording had 349 in that range, 6 of them new, and stays within 2.12 m of the original, so the error didn't add up. The build refuses a store without persistence, a second store, and a budget over 100,000. In the prefab, through its buttons: Save As with a typed name, the row showing the name and the size on the right, the details with the aircraft and pilots, a taken name asking before replacing (and cancelling), Save writing over the loaded one without asking, and deleting after confirming.

### Still to check

- Two real clients: another player's recordings arriving, copying from them, and their leaving with their player.
- How long a 50 KB save takes to reach the others.
- Whether VRChat's compressed size, which the real limit counts, is much below the raw bytes the budget counts. The compact format is close to random bits, so probably not.
- The save panel doesn't show a trimmed size as the handles move; it shows the size once it's encoded for saving.
- How the list scrolls with a VR laser and with a mouse.

## Exporting through the log

A button on the table exports the recording on the table to the log, for the converter to turn into a `.acmi` file, the same as the live export:

- **Your own recording, in the preview:** the text export from the recorder's full-rate arrays, ending with `TRIM <start> <end>` when it's trimmed. The converter cuts it with the same `Trimming` the compact writer uses, so Udon doesn't need to trim it. Its log ID gets `-trimmed`.
- **A shared, saved or loaded recording:** the compact bytes, base64 encoded, in the same chunked log lines after `JSTVC 1`, one line a frame. Its log ID gets `-shared`. At 27 KB per 10 minutes of 4 jets that's about 36 KB of text, a fraction of the text export, so it takes a few frames instead of seconds.
- **Frames are taken on a physics step, at its time** (`TV_Recorder.BeginFrame` and `FinishFrame`). A body that physics moves on this client is read in `FixedUpdate`, where its transform has no interpolation or extrapolation in it. Everything else, such as other players' aircraft, is read there and again in `PostLateUpdate`, once scripts have moved it, and interpolated to the step's time. Missiles and bombs that physics moves are read on physics steps too. Headless, at 150 m/s, vehicles that scripts move were up to 1.7 m from where they were at the recorded time, and 2.3 m in circles; now 0.001 m. A bomb's fall was 0.3 m off where physics put it, now 0.001 m.
- **The text export is the full quality recording:** every recorded frame, bullet and hit, with positions to a millimetre, times to 0.1 ms and rotations to a float's own precision. `TV_Recorder`'s EXPORT region has the layout. Recording times come from `Time.timeAsDouble`: a float clock would be 4 ms coarse after 9 hours in an instance, a metre of flight.
- **What Tacview can show beyond the flight is in it too:** who recorded it, the world's title and comments, each vehicle's registration, group, coalition and country, vertical g and throttle on every frame, and the afterburner, gear, flaps, air brakes, tailhook, on the ground, health and fuel as they change. Fuel is a fraction, with what a full tank weighs. Bullets say which vehicle and gun fired them. Values a recorder doesn't know are left out.
- **In Tacview** that's `Author`, `Title`, `Comments` (with the recording's quality), `Registration`, `Group`, `Coalition`, `Country`, `VerticalGForce`, `Throttle`, `Afterburner`, `LandingGear`, `Flaps`, `AirBrakes`, `Tailhook`, `OnGround`, `Health` and `FuelWeight`. A destroyed vehicle is `Disabled` until it respawns. `TriggerPressed` follows the recorded bullets. Bullets and weapons get their vehicle as `Parent` and its colour and coalition. Positions are written to a millimetre, angles to 0.001° and times to 1 ms.
- **Left out on purpose:** the height above ground, which needs a raycast per vehicle and frame; SaccFlight's angle of attack, which other clients only get as the larger of its two parts without a sign; indicated airspeed and Mach, which would be guesses about the air; and the fuel's weight unless **Full Fuel Kilograms** is set, since SaccFlight's fuel has no unit. On a client that isn't flying it, SaccFlight's airspeed is ground speed, since wind isn't synced.
- The converter decodes the compact format itself, a C# port of the Udon reader, and rebuilds the dropped frames with the same Hermite curve as the table. Its tests check that the C# and Udon readers give the same frames.
- Tacview gets the compact recording's accuracy: within about 3 m and 2.5° of the original, and bullets made up from bursts unless the writer stored them all. The file's comments say so.

## VRCUrl

A recording hosted somewhere VRChat can load strings from. The converter writes the compact bytes as they are next to each `.acmi` file, ready to upload. `VRCStringDownloader` hands back the download as bytes too (`ResultBytes`), so there's no base64: about 21 KB for 10 minutes of 4 jets. Decoding runs in slices over several frames, and the recording opens in the preview, like a saved one.

### Built

- **Converter:** writes `<name>.jstc` beside each `.zip.acmi`. A compact export (shared or saved) is written as the bytes it was logged as, so it isn't thinned twice; a text export is encoded by the C# writer. A text export has no player name, so its file's header has none.
- **`TV_UrlLoader`,** with a `TV_CompactReader` on the same object: `LoadUrl(url)`, `LoadPreset(index)` for URLs the world creator sets, or a `VRCUrlInputField` on `_LoadFromField`. Only the player who loads it downloads it. It decodes `ResultBytes` and opens the recording in the preview, where it can be trimmed, played for everyone, exported or saved, like a saved one. A failed download, an empty one, or bytes that aren't a recording each say so in the status.
- **Tested headless in ClientSim,** with the download stood in for so nothing goes online: the `.jstc` the C# converter wrote from the harness's own text export opens in the preview with all 16 vehicles and 13 frames. Garbage bytes and a failed download give their messages, and an empty URL isn't loaded.

### Still to check

- A real download in the client: which hosts work without untrusted URLs turned on, and that `ResultBytes` really is the file's bytes for a binary file, rather than text decoded and encoded again.
- VRChat allows one string download every 5 seconds, so a second load in that time waits in VRChat's queue.

## The prefab

`Tacview Table` holds the table, the player and its templates, the controls, the compact writer, the shared recording with one 200,000-byte chunk, saved recordings with a list of up to 50,000 bytes, the preferences, and the URL loader, with one world-space canvas wired to them. `TV_TableBuilder` builds it from code in a temporary scene, so the open scene isn't touched; it's built in Unity 2022.3, the oldest version the package supports.

- **Tested headless on Unity 6** with the `Tacview` prefab and three jets, using only the prefab's buttons: preview, play, play for everyone, save, load, export and the slot buttons all work, and the recorder finds the table's writer.
- **Two real clients:** see Testing.md for the checks that need the VRChat client.

## To verify before building on it

1. **Persistence:** how long 100 KB of player object data takes to reach the other players (at the measured 8 KB a second, about 12 s), and whether a late joiner gets it before they open the table. ClientSim doesn't sync, so this needs two real clients.
2. **String loading:** which domains `VRCStringDownloader` allows, how often it can be called, and whether players have to paste URLs into a `VRCUrlInputField`.
3. **Decoding in Udon:** bit-unpacking is measured (see "Compact format"). A VRCUrl download comes back as bytes, so there's nothing else to decode.
4. **Real noise:** done. See "Real network noise" in Compression.md.
5. **Sending:** that a late joiner gets the synced bytes, and that 280,496 bytes really fit in one serialization. The calculator already measured the rate, about 8 KB a second. Needs two real clients.

## Steps

1. Done: A read API on `TV_Recorder`: counts and array getters for `TV_Player`.
2. Done: `TV_Table` and `TV_Player`: the clock, the frame stepping and Hermite interpolation. Test it headless against a recorded flight: the models should be exactly at the recorded positions on frame times.
3. Done: Benchmark 16 aircraft on the table in the batch project.
4. Done: a model per vehicle type, at first from `tableModel` on the vehicle recorders and now from the model databases, and labels.
5. Done: `TV_PlaybackControls`: the synced clock and the lock. Tested headless in ClientSim with one player, so the networking itself isn't tested yet.
6. Done: The local preview: when a recording stops, the recorder can open it on the table with unsynced controls, and go back to the shared replay. Tested headless in ClientSim.
7. Done: Trim handles in the preview. Tested headless in ClientSim.
8. Done: The compact format: the C# reference writer and reader in the converter, and the Udon writer and reader, sliced over frames.
9. Done: Play for everyone: chunks of synced `byte[]`, decoding over several frames, and the shared replay loading once it's decoded. Tested headless in ClientSim; real networking isn't tested yet.
10. Done: The log export button: the preview's trimmed recording at full rate, and the shared recording in the compact format. Progress for every slow step. Tested headless, and with the converter on the harness's own log.
11. Done: Tracers, then events: pilots on the labels, leaving and returning, the kill feed, timeline marks, and jumping to kills.
12. Done: Missiles and bombs: recording, the Tacview export, the compact format and the table.
13. Done: The save flow: persistence with the storage budget, copying other players' recordings, and trimming saved ones. Tested headless in ClientSim; two real clients still need checking.
14. Done: VRCUrl loading. Tested headless in ClientSim with the download stood in for; a real download still needs checking.
