# Testing in VRChat

The package's editor tests, in `Tests/Editor`, cover the Tacview installer. To see them in Unity's Test Runner, add the package to the project's `Packages/manifest.json` as a testable: `"testables": ["software.kat.jetsim.tacview"]`. The converter's tests are in `Tools` and run on GitHub.

The headless tests run everything in ClientSim, which has one player and doesn't sync. These checks need the VRChat client. Use a world with the `Tacview` and `Tacview Table` prefabs and a few vehicles.

**Setup:** two clients, A and B, on different accounts, with A as the instance owner. Build & Test can start two clients on one PC. A third client, C, is for the late-joiner checks. Everyone needs the same version of the world. Write down how long each step marked "time it" takes. Do the two-client checks first, then VR, a real dogfight against Tacview, and Quest.

## Sharing

1. A records about a minute of flying, then clicks **Preview**. A sees the recording; B's table doesn't change.
2. A trims it, then clicks **Play for Everyone**. A's progress says it's sending, and B's says it's receiving. Time it. Both tables then show the recording paused at the start.
3. Play, pause, change speed, drag the timeline and jump between kills, on A, then on B. Both tables stay together within about a quarter of a second.
4. C joins while it plays. C's table loads it and plays at the same time as the others. Time it.
5. A leaves. The recording stays on B's and C's tables, and the controls still work.

## Lock

6. A clicks **Lock / Unlock**. B's playback buttons grey out and do nothing. B can still preview and export their own recordings, but can't play one for everyone.
7. B tries to play a recording for everyone anyway, through the API if it's handy. Nothing changes on anyone's table.
8. A unlocks. B's buttons work again. The Lock button is grey for B either way, and for A in the preview. Then A, the instance owner, locks and leaves. B, the new master, can use the controls and unlock them, but C can't. When A comes back, only A can.

## Same view for everyone

- A zooms, turns Follow Height on and changes the labels in the preferences. B's table changes the same way at once, and so does C's when C joins. B points at an aircraft in VR, and A sees the same one there.
- A locks the controls. B's zoom slider is grey, B's preferences say it's locked, and B can't change the table's view. B turns **Same View for Everyone** off, and then zooms and changes labels just for B. Turning it on again brings back the table's.
- In the preview, A's own view shows, and A's changes there don't change B's table.

## Live

- A clicks **Live** while B flies and shoots. A's table shows B's aircraft, trails, tracers, missiles, flares and a kill, a little behind, and smoothly. A's tablet stays where it is.
- Live is the table's: B's table goes live too, and so does C's when C joins. A zooms, follows an aircraft in a slot and turns Follow Height on; B's table does the same, and B points at an aircraft in VR and A sees the same one there. A and B each keep their own labels. A goes back with **-10**; B's table stays live. A locks the table; B can't stop live or zoom. A clicks **Stop Live**: both go back to the shared replay, and A's tablet stays where it is.
- A records while watching live, stops, and goes back across the moments it started and stopped with **-10**. It goes on without a gap. The preview of that recording starts where the recording did, and its export opens in Tacview from there.
- A binds keys to **Back 10 Seconds**, **Forward 10 Seconds** and **Live**, and uses them in live.
- A goes back with **-10** and the timeline to watch the kill again, then clicks **Live**. Then A goes back and plays at 200% until it catches up. A clips the kill, saves it with **Save As**, exports it, and plays it for everyone. An earlier recording of A's that wasn't saved is still there and unsaved.
- A starts recording while watching live, then stops. It goes on without a jump you'd notice, and the recording plays the same in the preview. A recording A hadn't saved before is still there after closing live, and saves.
- Two tables, or A and B both watching: each sees it.
- Watch for ten minutes in a busy fight, and note the frame rate with live on and off.

## Saved recordings

9. A stops a recording and, without a preview, clicks **Save As…**, which says it's the new recording. With a shared recording on the table, a button in the window switches to that. A types a name with the VRChat keyboard, and saves. On B, **Player >** shows A's recordings, with the new one under that name and naming A as the recorder. Time how long it takes to appear for B. Selecting it lists the pilots who flew in it.
10. B selects A's recording, clicks **Load**, then **Copy to Mine**. B's list now has it, and it plays the same.
11. A leaves and rejoins. A's recordings are still there. B saw A's list go when A left.
12. A saves until the budget is full. The next save says it's too big, with the most room left, and nothing is lost.
13. A loads one of their recordings, trims it, and clicks **Save**. It's written over without asking, smaller, and it plays the same over the part that was kept. **Save As…** with the same name asks first, and **Cancel** leaves it alone.
14. A selects a recording and clicks **Delete**. The window names it; confirming removes it.
15. Scroll the list with a VR laser and with a mouse, by dragging it or its scrollbar, with more recordings than fit. Walking around with a thumbstick doesn't scroll it or move the selection.
16. Build a world with the table and no `Tacview Player Object`. The build adds one, and saving works.

- **Save** on the table's recording panel, after stopping a recording, opens **Save As** with it. **Save** on the `Tacview` prefab's panel saves it whole straight away, named after the date, also with another recording in the table's preview and far from the table. Both are grey while recording and once it's saved. With no room left, the panel says it's too big.
- **Export** next to it, on either panel, writes the last recording to the log, and the converter turns it into the whole recording. It's grey while recording and while exporting, and Save goes grey once it's done.
- A recording saved before the first release isn't read. It stays in the list and can be deleted.

## Preferences

- Open **Preferences** with a VR laser and a mouse. A click on the UI around the window closes it; one on the window, or dragging its list and letting go outside it, doesn't. Scroll it, and pick each **Declutter Level**. The labels and lines change straight away, only for whoever picked it. Changing one setting makes the level Custom.
- **Text Size**, **Scale**, **Outline Thickness** and **Trail Opacity** change straight away, only for whoever set them, paused and playing, and leave the declutter level alone. Zoom in slowly from the whole map: aircraft keep their size, then grow with the map.
- Pointing at a button plays a sound, in VR with a pulse in the hand that points at it, and not in the other, with either hand and with both on the UI. A click plays another: closing and cancelling, opening, on and off, and steps differ. Greyed-out buttons do neither, and nor does the dark part around the window. Lists still scroll by dragging a row. On the recording panel by the runway too.
- **Reset to the World's Defaults** asks first, then puts every setting back, also after rejoining. A fresh player starts with the world's defaults.
- **Credits** opens over the preferences and scrolls, **Back** goes back to them, and a click beside the window closes both.
- Sort the recordings by date, name, size, author, duration and last saved, both ways round. The selected one stays selected, Load, Delete and Copy to Mine act on it, and the sorting is the same after rejoining. By last saved, one saved over or copied goes first. A click beside the menu closes it.
- The tablet can be picked up by its edge on desktop and in VR, with either hand, and stays where it's let go. Its UI works in the other hand's laser while it's held, and after it's let go. Only its own player sees it. The table works with it away from the zone, and it goes home after being left behind.
- On desktop, keys can be bound, unbound and all reset, and one another action has is only taken after asking, which says whose it is. Esc, a click on the same key or a click anywhere else leaves the key as it was. They're the same after rejoining. They do nothing while typing a name or a URL. In VR there's no Keybinds button.
- The turtle and the rabbit change the speed by the Playback Speed Step, down through 0% to -800%. Backwards, aircraft, tracers, flares, missiles, explosions and kills undo themselves, for everyone, and it stops at the start. Play at 0% goes on at 100%.
- Look at the replay so terrain is in front of it, in VR too. Aircraft, labels, trails, lines, missiles, tracers and explosions show through the terrain, dimmer, but not through walls or players. Labels' text looks as it did.
- The lock can't be clicked in a preview only you see.
- The preferences have no View Radius. **View Radius** on the `TV_Table` (10 m in the prefab) changes how far the replay reaches, how close you have to be and where the tablet's home is. Terrain, aircraft, labels, trails, missiles, tracers and flares fade out at its edge, against the ground and against the sky.
- With the main light's shadows on, zoomed in so the terrain reaches past the View Radius, shadows past it fall on what's really there, such as the floor, and none come from the hidden terrain. Inside it, the terrain still shades itself.
- Label opacity off leaves only text, also in the outline's color. The health and fuel bars are behind their lines at every text size, and their colors change as they go down.
- Trails of a jet that rolls hard are smooth, and labels' outlines don't flicker from a few metres away.
- Loading a recording and selecting one to see its pilots each show a progress bar, and a URL that downloads a spinner.
- A button that's pointed at is clearly brighter, and the runway panel's text stays on one line while it saves.
- The kill messages have both players' names in their sides' colors. Missiles, bombs and shooting have marks on the timeline.
- Disabled buttons' text and icons are dim, and bright again when they're enabled: lock and unlock, select and deselect a recording, start and stop recording.
- **Icons** changes every icon to another pack, on the runway panel a second later. They're crisp from close and from across the table, also in VR. Play, Show and Lock show what a click does.
- A step up sounds higher than a step down, and higher values higher.
- **UI Sounds** and **Haptics Strength** go from Off to 200%, straight away.
- Rejoin: they're as they were, on every table in the world, and your saved recordings are still there.
- In VR, in both eyes, from across the room: lines and trails stay whole and steady as you move your head, and get fainter with distance rather than broken. A trail seen edge on fades away.
- In VR, in both eyes: the lift vector is solid red, the waterline dashed, and the lines stay on the aircraft while zooming and fade out at the edge of the view.
- The white outline in VR, in both eyes, moving your head and zooming: it doesn't shimmer, and it's the same width on every side. Turn it off and on in the preferences. A plane that's destroyed fades without turning white. A near plane keeps its line in front of a far one, and labels behind a plane are hidden by it. Lines and trails show over planes behind them, and a plane, also a taxiing one, isn't covered by its own trail.
- Judge the defaults: 200% text, 100% scale, a 1 px outline, 20% trails, callsign and type, fuel in percent, and the distance lines.
- **Fuel** on the label matches the cockpit gauge, in percent, in pounds with **Full Fuel Kilograms** set, or both. In a shared and a saved recording it changes in steps of about 10 seconds.
- **HP** on the label is 100%, drops as the plane is hit in the replay, and is the same in a shared and a saved recording.
- Labels, lines and effects behind the menu don't show through it, and ones in front of it do show.
- The trail of an aircraft that tumbles or spins has no light lines across it.
- Lines and trails start at an aircraft's centre of mass, and its model sits where it did, with its wheels on the ground when parked.
- Clicking a slider and then walking with the keys or a thumbstick moves neither it nor anything else in the UI.
- The lines of a parked aircraft are as wide and smooth as those of one in the air.
- A line with the distance in nautical miles joins each aircraft to its nearest living bandit, follows both, and goes away when either dies or leaves the table. Two that are each other's nearest share one. Parked aircraft count too. The setting turns them off and on.
- Put a label beside the same moment in Tacview, with IAS recorded or not: the numbers are close.

## Looks

- A table model with an opaque material has no white inside its shape. It doesn't receive shadows.
- Drag the timeline back and forth, fast and slowly. It stays smooth, and the trails of aircraft and weapons are back soon after it stops.
- An AGM has its own model on the table.
- Missiles and bombs have a thin line behind them, in their launcher's light colour, that stays a while after they hit. Turning **Trail Opacity** off hides it.
- Missiles and bombs are at the same scale as the aircraft, with a white outline that shows them at every zoom. The outline setting turns theirs off too. Flares and chaff show at every zoom.
- A second realtime light doesn't change the models or the terrain.
- Press **Bake Terrain**. At 96 × 96 the ground looks fine zoomed out and in.
- Change a table model and build. Its outline follows the new shape.
- With JetSim - Tacview Models in the world, load a converted DCS recording. Helicopters, tanks, SAM sites, ships and tankers show as models of their kind, not the SF-1.
- In the same recording, zoom out until labels pile up. In VR and on a desktop, overlapping labels fold into one ending in +N more, and walking round the table regroups them within a second. Put a folded aircraft in a focus slot: it gets its own label. Turn off **Merge Overlapping Labels**: every label shows again. On Quest, write down the frame rate with merging on and off.
- In the same recording, rotors and propellers are see-through discs in their side's colour, with no outline, from above, the side and below. They fade with the aircraft at the View Radius and when it's destroyed.
- In VR, walk round the table, look down on it from above and tilt your head: every label faces you, readable, and is turned the same way in both eyes, with no doubled text. In a mirror, the labels face the mirror's camera. Through VRChat's camera and its drone, from above and from the side, the labels face the camera. Labels, outlines and lines stay with their aircraft while playing, paused, scrubbing and zooming, and when the table is moved.
- With two tables in the world, load a recording on each and walk from one to the other: the one you're at shows its replay, and the other is off as if you had walked away. Walking back shows it again, in step.
- On Quest, everything on the table shows in both eyes, the controls work, and a recording shared from PC loads and stays in step. Write down the frame rate at the table during a replay, in VR on PC too.

## Loading from a URL

17. Convert a log, and host one of the `.jstc` files on GitHub (a raw file link), and another somewhere not on VRChat's allow list.
18. With untrusted URLs off, load the GitHub one: it opens in the preview and plays like the original. The other one says it couldn't download, until untrusted URLs are turned on.
19. A plays the loaded one for everyone. B's table shows it, although B never downloaded it.

## Export and Tacview

20. Export the preview, a trimmed preview, the shared recording and a saved one. Convert the log. Each opens in Tacview, the shared and saved ones name their recorder as the author, and the trimmed ones start at the trim.

## SaccFlight

21. A real dogfight: guns, a missile and a bomb that hit, a kill, a respawn, a take-off and a landing. In Tacview and on the table: tracers, the missile's path and the bomb's fall, the explosions, the kill on the timeline, and the respawned plane coming back.
22. Export that fight's preview and its shared recording. In Tacview the preview's bullets are the real ones, and the g, throttle, gear, flaps, hook, air brakes and trigger match what happened, for your own jet and for another player's. On the table, the shared recording's tracers leave each gun where it fired, at the right angle. Try an angled gun and a turret if you have them.
23. In the full log export of that fight, another player's jet flies as smoothly as your own, with no stepping between frames.
24. Send that log, so the frame-thinning tolerances can be checked against real noise.

- The panel counts up while recording. Recording again without saving or exporting asks first, and Cancel keeps the recording.
- Saving your own new recording writes the full export to the log by itself.
- Drop flares and chaff, hit someone and get hit, and climb out. In Tacview, from the full export and from a shared one: the flares and chaff, "X hit Y" messages, and Unoccupied as the pilot.
- A death in Tacview fades the plane out over a second, and the explosion grows and fades.

## Zoom

- Drag **Zoom** in the preview and in a shared replay, paused and playing. The view follows the fight smoothly, tracers and missiles stay with the aircraft, nothing shows past the View Radius, and the other client's table doesn't zoom. The terrain moves and grows with the aircraft, and is cut off at the table's edges. Labels, trails and the trim handles look right in VR, in both eyes. Drag it with a VR laser too.
- Zoom is the fit in the middle of the slider, says 100% there, goes all the way in at the left and out to the whole map at the right, faster further from the middle. Aircraft never shrink below their least size.
- Loading a recording opens zoomed on where its aircraft are, not on the whole map, and the slider stays in the middle.
- Turn **Zoom to Fit** on and play a fight where the aircraft spread out and come together again: the zoom follows them smoothly every frame, without lagging or jumping, and the slider doesn't move. Put two far apart aircraft in the slots: both stay near the edge of the view, every frame. Drag the slider in a little: the view stays that much closer than the fit while it changes. Then off: the zoom goes back to the busy area's.

## Graph

- Open **Graph** with a VR laser and a mouse. It covers the whole tablet, and only **Close** closes it. Its lines and names are in the sides' colours, a second aircraft of a side in a colour of its own, and the list has each aircraft's callsign and type. Read the lines and the 0 on the left in VR, in both eyes, from a step back.
- Its playback buttons and timeline work like the table's, on A and on B in a shared replay, and grey out for B when A locks. Clicking the chart does nothing.
- Put two aircraft from a real dogfight in **Slot 1** and **Slot 2** from the graph. The bar moves to slot 1's end when slot 1 gets behind slot 2 pointing at its tail, to slot 2's when slot 2 does, and stays near the middle when they're side by side or tail to tail. A head-on pass is neutral on the bar, and both labels say DEF. Compare it with what the pilots say happened.
- Turn on **Advantage** in the preferences: each label has an advantage bar, such as 5% (Neutral) or -40% (Defensive), filling right in green when offensive and left in red when defensive, and it changes when the slots change.
- On Quest, open the graph during a replay and write down the frame rate with it open and closed.

## Walking away

25. Outside the table's zone, its UI is off and nothing on it moves. Walking in turns it on, with the shared recording at the same time as everyone else's.
26. A plays a recording for everyone while B is away. B's table decodes it only when B walks up, and is in step.
27. B walks off during a replay, gets into a jet parked inside the zone and flies away, and comes back in it or on foot. The table is off while B is away and on when B is back.
28. A starts a share and walks away while it's being sent. B still gets it.
29. With a frame time graph open: nobody recording and nobody at the table looks the same as a world without Tacview.

