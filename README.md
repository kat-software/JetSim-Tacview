
<h1 align="center">JetSim - Tacview</h1>

<div align=center>
  <a href="https://github.com/kat-software/JetSim-Tacview/actions"><img alt="GitHub Actions" src="https://img.shields.io/github/actions/workflow/status/kat-software/JetSim-Tacview/release.yml?style=for-the-badge"></a>
  <a href="https://github.com/kat-software/JetSim-Tacview?tab=MIT-1-ov-file"><img alt="GitHub license" src="https://img.shields.io/github/license/kat-software/JetSim-Tacview?color=blue&style=for-the-badge"></a>
  <a href="https://github.com/kat-software/JetSim-Tacview/releases/latest/"><img alt="GitHub latest release" src="https://img.shields.io/github/v/release/kat-software/JetSim-Tacview?logo=unity&style=for-the-badge"></a>
  <a href="https://github.com/kat-software/JetSim-Tacview/releases/"><img alt="GitHub all releases" src="https://img.shields.io/github/downloads/kat-software/JetSim-Tacview/total?color=blue&style=for-the-badge"></a>
</div>

![JetSim](https://raw.githubusercontent.com/KitKat4191/JetSim-VCC-Listing/main/Website/banner.png)

## Introduction

This system allows players to record and export Tacview `.acmi` files from VRChat flight worlds.

---

## Dependencies

* VRRefAssist [VCC](https://livedimensions.github.io/VRRefAssist/), [GitHub](https://github.com/LiveDimensions/VRRefAssist).
* TextMesh Pro's essentials in the project, for the labels and the UI: `Window > TextMeshPro > Import TMP Essential Resources`.

---

## Installation instructions

1. Install the dependencies
2. Add this package `JetSim - Tacview` to your project by following one of the options below

### Option 1: VCC

* Add the following listings to the creator companion
* [VRRefAssist VCC listing](https://livedimensions.github.io/VRRefAssist/)
* [JetSim VCC listing](https://kitkat4191.github.io/JetSim-VCC-Listing/)
* Manage Project > JetSim - Tacview > Add package (+)

The VCC *should* install the dependencies for you as long as all the listings were added. If it doesn't then go to `Settings > Packages` in the Creator Companion and double check that the packages were installed, and are enabled in the **Community Repositories** list.

### Option 2: UPM

* On the top bar in Unity click `Window > Package Manager`
* Click the `[+]` in the top left of the `Package Manager` window
* Select `Add package from git URL...` in the dropdown menu
* Paste this link: `https://github.com/kat-software/JetSim-Tacview.git?path=/Packages/software.kat.jetsim.tacview`
* Click `Add` on the right side of the link input field

### Option 3: `.unitypackage`

* Download the `.unitypackage` from the [latest release](https://github.com/kat-software/JetSim-Tacview/releases/latest)
* Drag the `.unitypackage` from your downloads folder to the `Project` tab in your open Unity project

---

## Recording

The recorder works with any flight system. The `Tacview` prefab has a `TV_Recorder` and a recording panel, and the table has a panel too. A panel starts, stops, saves and exports recordings, shows how long it's been recording out of the longest it can be, and asks before replacing a recording that isn't saved or exported. From your own UI, call `StartNewRecording` and `StopRecording` on the recorder, which don't ask. A recording also stops by itself after **Max Recording Minutes**.

Every vehicle needs a vehicle recorder:

* **Any flight system:** `TV_GenericVehicleRecorder` records position, rotation and speed. It follows the Rigidbody under it, or **Tracked Transform** if you set one. Set **Centre** to an object at the point it turns around, such as its centre of mass, and that point is recorded; SaccFlight aircraft use their own.
* **SaccFlight:** `SaccAirVehicleRecorder` also records pilots, take-offs, landings, hits, kills, flares and chaff. It adds itself to its SaccEntity's extensions on build. It only turns on when SaccFlight is in the project, so the package still compiles without it.
* **Another flight system:** subclass `TV_VehicleRecorder`, return the speed, and call `RecordPilot` (with an empty name when the pilot leaves), `RecordTakeOff`, `RecordLanding`, `RecordDestroyed`, `RecordRespawned`, `RecordHit`, `RecordFlares` and `RecordChaff` from its events. A destroyed vehicle stays hidden in replays until `RecordRespawned`.

Missiles and bombs are recorded too. Put a `TV_WeaponRecorder` on the weapon object: turning on starts its flight, and turning off ends it. Set it to guided for missiles, or guided ground attack for ones the table shows with their own model, which are sampled 10 times a second, or to a bomb, which only needs its rigidbody: the fall is worked out from the release with gravity and drag. SaccFlight's `DFUNC_AAM`, `DFUNC_AGM` and `DFUNC_Bomb` weapons get a `SaccWeaponRecorder` on build, which ends the flight when the weapon explodes. In Tacview they're missiles and bombs with their launcher as parent.

To give them their real names, such as AIM-9X, select the aircraft's `SaccAirVehicleRecorder`: **Missiles and Bombs** at the bottom of its inspector has a name for each launcher's weapon, and builds leave the names alone. For other flight systems it's **Display Name** on the `TV_WeaponRecorder`. Tacview picks the 3D model by the name, so use one it knows.

For Tacview, a vehicle recorder also has a **Registration**, **Group**, **Coalition** and **Country**, and the `TV_Recorder` a **Title** and **Comments**, all optional. SaccFlight vehicles also record vertical g, throttle, afterburner, gear, flaps, air brakes, tailhook, health and fuel. Tacview only shows fuel by weight, so set **Full Fuel Kilograms** to see it there. Another flight system can fill those in by overriding `GetTelemetry`. Health and fuel are in shared and saved recordings too; the rest is only in the full log export.

Vehicles in the scene are found on build. Call `RegisterVehicle` for one spawned later; it joins from the next recording on. A vehicle whose object is turned off leaves Tacview until it's turned back on.

In Tacview, pilots show up as pilot names, and the rest as TakenOff, Landed and Destroyed events. A kill also gets a message naming both aircraft, since ACMI has no killer field, and so do hits, once for hits that keep coming. An aircraft nobody is in has the pilot Unoccupied. Flares and chaff are worked out from when they were dropped, so they're in every kind of recording.

---

## The replay table

Drop the `Tacview Table` prefab into the world, next to the `Tacview` prefab. It has everything wired together: the table and its map root, the replay player, the playback controls with a timeline, trim handles and kill marks, playing for everyone, saved recordings, loading from a URL, and a UI for all of it.

* **The map:** set the `TV_Table`'s **World Centre** (its height should be the ground's), **Scale** (world metres per map unit, 12,500 by default, so the 1.6 m table shows 20 km) and **Map Half Size**. The terrain is made from the world's colliders and a picture from above, on build if there's none yet; press **Bake Terrain** on the `TV_Table` after changing the world. Anything else for the map goes under **Table/Map/Map Content** in world coordinates at its real size, with the `KatSoftware/JetSim/Tacview/Map` shader, which cuts it off at the table's edges. Turn off **Bake Terrain** if you bring your own terrain.
* **View Radius:** on the `TV_Table`, how far from the table's middle it shows things, 10 m by default, in a cylinder that fades out over its outer 20%. Players can't change it, so build the room around it: nothing shows past it, not even shadows. The table's zone and the tablet's home go with it. A map that's bigger than that only shows whole with a bigger radius.
* **The zoom:** the **Zoom** slider zooms in and out from a fit: in the middle, at 100%, the table shows just what fits, and it goes 100 times further out at the left end, as far as the whole map, and 100 times closer at the right. Each step from the middle goes further than the one before it, so near the fit it's fine and at the ends quick. With **Zoom to Fit** on in the preferences, the fit follows what's in focus every frame: both focus slots when they're full, or else the moving aircraft as they spread out and come together. Off, it's where most of the recording's aircraft fly. Either way the slider stays where you put it. The map, the aircraft and everything else get bigger together, and the view follows the middle of the moving aircraft sideways. **Follow Height** keeps the lowest aircraft just over the table too, so the ground sinks under it.
* **Graph:** the **Graph** button, by **Preferences**, opens a graph over the whole tablet, of one value over the last 20 seconds, a line per aircraft in its side's colour; a second aircraft of a side gets a colour of its own. Its right edge is now, and it moves with the clock. **-** and **+** at its top make the span shorter or longer, from 5 seconds to 10 minutes. It starts with (KE + PE) / mass, the energy each aircraft has for its mass, which is ½v² + gh, so it compares two aircraft's energy through a fight whatever they weigh, even as their mass changes. **Values and Aircraft**, by **Close**, picks any other value a label can show, or the advantage, and which aircraft have a line. It lists every aircraft, with its callsign and type, and no ground units or ships. Nothing is ticked at first, and then the graph draws the aircraft in **Slot 1** and **Slot 2**; once any are ticked, it draws only those. It draws 16 at most, so with 16 ticked the others can't be until you untick one. Under the graph, each aircraft's pilot is in its line's colour. A faint grid under the lines marks round times and values, with a brighter line at 0, and a 0 on the left, when it's in view. Under that are **Slot 1** and **Slot 2**, with a bar between them for the advantage between what's in them: towards slot 1's end when slot 1 is offensive, in the middle when it's neutral, and towards slot 2's end when slot 2 is. Under those are the playback controls, which are the table's. The graph is only yours, and works the same in live.
* **Focus slots:** **Slot 1** and **Slot 2**, beside the zoom, each hold an aircraft or a weapon, like Tacview's two slots. Click one to pick from every vehicle of every side, aircraft first, then ground units and ships, then the weapons in the air at that moment. Zoomed in, the view follows what's in the slots instead of all the aircraft: the one, or the middle of the two. A weapon stays where it was launched before then, and where it ended after. With both full, **Zoom to Fit** in the preferences, off at first, zooms every frame so both stay on the table. **None** empties one again; with both empty, the view follows all the aircraft. The labels of the aircraft in the slots are written every frame; the others take turns, a few times a second each.
* **Models:** each vehicle and weapon gets the model of its name from the model databases, or else the model of its object type, as Tacview does: a helicopter without one of its own is drawn as a helicopter, a tank as a vehicle. The databases are in Tacview's format, picked in **KatSoftware/JetSim/Tacview/Table Models**, and given to the players on every build. Add your own aircraft in `Assets/KatSoftware/JetSim/Tacview/Models/Database/Default Properties`, as an XML file naming each vehicle type and its model's path, such as `Assets/Jets/F-15.prefab`, at its real size in metres; the table scales it with the map. A model with Unity's default material, such as an FBX imported without materials, gets a copy with the table's model material in `Assets/KatSoftware/JetSim/Tacview/Tacview Models/Prefabs`; give others a Tacview shader, or the build stops and names them. **Move Recorders' Table Models to the Database** in the same menu, also run on build, moves the **Table Model** that earlier versions set on vehicle recorders into that folder's `World.xml`. The missile, AGM and bomb models are from SaccFlightAndVehicles (MIT), and so is the SF-1, simplified, in this package's own database. Spinning rotors and propellers are see-through discs, as in Tacview. Its pivot goes where the tracked transform's is. That fallback model is under **Player/Templates**, where the label, line, outline, trail, explosion, tracer, flare, missile and bomb templates are too. At 1× a 15 m aircraft is 1.2 mm on the table, so **Model Scale** on the player can make them bigger than real. The main directional light, vertex lights and light probes light the models and terrain; other realtime lights don't. Models, trails and label borders have the vehicle recorder's colour. Building makes a mesh for each model's outline, in `Assets/KatSoftware/JetSim/Tacview/Outlines`; it's drawn along the model's edges. Models' materials are drawn at a render queue of 2995 at least, so opaque ones don't receive shadows on the table.
* **Models in Tacview:** **Make Tacview Installer**, in the **Table Models** window or the menu, makes a zip that puts the world's own models into the real Tacview, so replays exported from the world show them there too. It has the objects of the picked groups from this package's database and the project's, as Tacview's XML and OBJ files; other packages' are Tacview's own, which players have already. Models in the project become OBJ files in Tacview's axes. Each vehicle's model is moved so its origin is the vehicle's centre, the point its recorder records (the centre of mass for SaccFlight), taken from the first vehicle of that type in the open scenes, so open the world's scene first. An object without a Base from Tacview gets Tacview's Core object of its type, such as `Core.FixedWing` or `Core.Missile`: Tacview only draws objects that get `Visible` from its `Core.Default`, and loads the model of one without it but never shows it. Objects named `*` are left out, since what's installed is for every replay Tacview opens, and so are the names in a picked group from another package, with a warning, as Tacview has a model for them. Every file is named after the **World Name**, such as `JetSim.MyWorld.SF-1.obj`, so keep it the same. Make it again whenever the database changes and share the new zip: players extract it and run `Install.cmd`, which replaces what the last version installed, or `Uninstall.cmd`. The models' licenses go in the zip too.
* **Preferences:** a window with what each player's own labels and lines show. See below.
* **The tablet:** the UI is on a tablet each player has one of their own of. Pick it up by its edge and take it along: the table works for you while it's with you, as if you stood at it. Let go of, it floats where it is, even when you walk away. The tablet keybind puts it back at its home at the edge of the view. Turn **Tablet Home** around the table's middle to put that on another side, or empty the tablet's **Table Middle** to have it stay where you put it. **Tablet Size** in the preferences is from 50 to 200%.
* **Live:** the table shows what's happening in the world now, for everyone at it, about 0.6 s behind: aircraft, trails, labels, guns, missiles, bombs, flares, chaff and kills. It works like a live stream. Go back with **-10**, the timeline or the kill buttons, and play, pause or change the speed there; it plays on behind, and catches up if you play it faster. Going back, pausing and the speed are each player's own. **Live** jumps back to now, and **Stop Live** closes it for everyone; the lock decides who can open and close it. While nobody's recording, it keeps the last **Live Buffer Minutes** on the `TV_Recorder`, 10 by default. While you're recording, it shows the recording itself, so nothing is captured twice, and you can go back across where a recording starts or stops.
* **Trimming:** the trim handles sit under the timeline, each right under where the playback handle is at its time. Moving one seeks there, so the table shows where the cut is.
* **Clips:** in live, the trim handles pick a clip, at first the 30 seconds before where you're watching. **Save**, **Save As**, **Export to Log** and **Play for Everyone** then use the clip. Your last recording isn't touched, saved or not, and the recording panel's **Save** still saves that.
* **-10 and +10:** skip 10 seconds back or on, in every mode. In the shared replay they move it for everyone.
* **Same view for everyone:** what the table shows, the labels and their looks, sizes, lines, trails, the zoom, Follow Height and the focus slots, is the same for everyone at it, so anyone pointing at something sees what the others see. Changing them changes them for everyone, unless the controls are locked to you. A player can turn **Same View for Everyone** off at the top of the preferences, to use their own. Sounds, haptics, icons, the tablet's size and the speed step are always each player's own, and so is everything in the preview, which only they see. Live has the table's zoom, Follow Height, focus slots and fitting them, so things are in the same place for everyone, but each player's own labels and looks. **Default Table View** on the `TV_Preferences` turns it off for a world.
* **Keybinds:** desktop players can bind keys in the preferences, under **Keybinds**: play, 10 seconds back or on, speed, kills, zoom, Live, recording, the tablet and more. None are bound at first. Players in VR or on a phone don't see it. Keys do nothing while typing in the table's own fields, but Udon can't tell when someone types in VRChat's chat.
* **The zone:** the table only does anything for players inside its **Zone** trigger, a sphere one and a half times the table's **View Radius**, 15 m by default, so the table is on before you reach what it shows. Outside it, the UI and replay are off, and a shared recording isn't decoded until they come. A trigger of any other shape stays the size you make it.
* **The lock:** add display names to the controls' **Allow List** to let them use the controls while they're locked, besides the instance owner. The master can too, while the instance owner isn't there.

The UI is a plain starting point; restyle or replace it, keeping the buttons' events. **KatSoftware/JetSim/Tacview/Rebuild Table Prefab** rebuilds the prefab from code.

### Preferences

**Preferences** opens a list of what the labels and lines show, and how big things are. **Close**, or a click on the UI around it, closes it. Each player has their own, saved in their player data and the same on every table in the world. **Declutter Level** sets what the labels and lines show, and changing any of that makes it Custom:

* **No Labels:** no labels and no lines.
* **Names Only:** the pilot's name, and no lines.
* **Default:** the pilot's name, callsign and type, IAS, ALT, G, SE, fuel and HP in percent, as bars, the distance between the slots, the lift vector line and the waterline.
* **Debrief:** for going over a fight: the pilot's name, callsign and type, IAS, Mach, AoA, turn rate, turn radius, specific energy, the distance between the slots and the advantage, with the lift vector and waterline lines.
* **Custom:** keeps everything as it is.

| Setting | In the label | |
|---|---|---|
| Pilot Name | The name, or Unoccupied | |
| Callsign and Type | Both, on a line | |
| Speed | IAS, CAS, TAS | Knots. Any of the three. IAS and CAS are the same here, since no aircraft has an instrument error |
| Mach | Mach | |
| Vertical Speed | VS | Feet per minute |
| Angle of Attack | AoA | Degrees |
| G-Force | G | |
| Turn Rate | TRT | Degrees per second |
| Turn Radius | TRD | Feet |
| Energy | KE, PE, SE | Feet. Kinetic, potential and specific energy, any of the three |
| Fuel | Fuel | A bar with percent, pounds or both in it, blue, then orange from 25% and red from 10%. Pounds are percent for a vehicle without **Full Fuel Kilograms**. Left out where the fuel isn't known |
| HP | HP | A bar with the percent in it, green, then orange from 60% and red from 30%. Left out where the health isn't known |
| Distance to Bandit | | On a line from the aircraft in **Slot 1** to the one in **Slot 2**, in nautical miles. Only while both are alive and over the table |
| Advantage | ADV | A bar from the middle, to the right in green when offensive and to the left in red when defensive, with how much in percent, below 0 when defensive, and Offensive, Neutral or Defensive, as in -40% (Defensive), against the other focus slot's aircraft, or else the nearest of another colour. Offensive is behind it, pointing at its tail. Defensive is when it points at you: from behind, head-on, or at your side. Side by side or tail to tail is neutral. It's worked out every frame, from where the aircraft are drawn between the recording's frames |
| Lift Vector Line | | Solid red, as in Tacview. Aircraft only, as are the 3-9 line and the waterline: ground units and ships get none |
| 3-9 Line | | Solid, in the aircraft's light colour. Tacview has none; it has this look for its course line |
| Waterline | | Where the nose points: dashed, in the aircraft's light colour, as Tacview's heading line |

The rest has nothing to do with the declutter level:

* **Text Size:** the labels', 50% to 400% of the prefab's, 200% at first. Labels also grow with **Scale**, below, as the aircraft do.
* **Trail Opacity:** next to the aircraft, from where trails fade with age. Off, or 10% to 100%, 20% at first. Missiles and bombs have a thin line behind them, as in Tacview, which is always as strong. Off turns it off too.
* **Scale:** how much bigger than real the aircraft and weapons are, 50% to 1,000%, 100% at first, with their explosions, trails, lines, labels, tracers, flares and chaff. It's on top of the player's **Model Scale**.
* Zoomed out, aircraft and weapons stay at least 1:600 times the **Scale**, so a 15 m jet is at least 25 mm on the table. Zoomed in past that, they grow with the map.
* **White Outline:** around each aircraft, as Tacview's selected objects, and around missiles and bombs, where it's always as thick, so they show however small they are.
* **Label Opacity** and **Label Text Opacity:** how see-through labels' backgrounds and outlines are, from off to 100%, and their text, from 1 to 100%. The background is 10% at first. **Text in the Outline's Color** gives the text its side's color, and is on at first.
* **Labels at the Top Right, Like Tacview:** each label starts just right of its aircraft and goes up and right from there, instead of sitting above it in the middle. Off at first.
* **Label Text on the Left:** each line starts at the label's left edge, as Tacview's do, instead of in the middle, wherever the label is. Off at first.
* **Labels on Ground Units and Ships:** labels everything on the table. Off at first, so only aircraft have one.
* **Only Names Outside Focus:** with an aircraft in a focus slot, the others' labels show only the pilot and callsign, and the focused ones every line turned on. On at first.
* **Merge Overlapping Labels:** labels that overlap from where you stand fold into one, the focused aircraft's or else the nearest, which ends with how many more there are, such as +3 more. Putting one of them in a focus slot gives it its own label again. On at first.
* **Altitude (ALT):** above sea level, in feet. Off at first.
* **Line Thickness:** the lift vector's, 3-9 line's and waterline's, from 25 to 800%.
* **Playback Speed Step:** how much the speed buttons change the playback speed, 5, 10, 20, 25, 50 or 100%. 25% at first. The speed goes from -800%, backwards, through 0% to 800%. At 0% the replay stands still, and Play sets it to 100%.
* **Outline Thickness:** in pixels of a picture 1,440 pixels high, 0.5 to 8, 1 at first. A thicker one shows on smaller aircraft too.
* **Map Scale:** how big the map is drawn on the table, 0.25 to 4 times the size the world gives it, 1x at first. The view radius stays the world's, so a smaller map shows more of it around the middle. It's the table's in the shared replay and in live, as it changes where things are, and yours in your own view and the preview.
* **Height Exaggeration:** stretches heights 1 to 5 times, so terrain and altitude differences stand out, 1x at first. Only where things are stretches: aircraft, weapons and labels keep their shapes. It's shared like **Map Scale**.
* **Icons:** which pack the buttons' icons are from: Lucide, Tabler, Phosphor, Material or Font Awesome.
* **UI Sounds:** how loud the buttons' sounds are, from off to 200%.
* **Haptics Strength:** how strong the pulse is when a VR hand points at a button, from off to 200%.

**Share Preferences**, near the end: **Export** puts your preferences and keybinds in the field above it as text, to copy and keep or give to someone. Paste such text into the field and **Import** makes them yours, and saves them. Whether you see the table's view stays as it is.

**Reset to the World's Defaults**, at the end, puts everything back to what the world has, after asking. Set what that is in **World Defaults** on the table's `TV_Preferences`. It's also what players have until they change something. With several tables, give them the same.

A UI of your own gets sounds and haptics from a `TV_UIFeedback` on its canvas. It needs buttons with a Color Tint transition. A click's sound is another entry in the button's **On Click**, such as `_Click` or `_Back`. Its icons are RawImages listed in a `TV_UIIcons` on the canvas. Add a CanvasGroup to a button to dim its text and icon while it's disabled.

**Credits** in the preferences says who made what's in the package. Please keep it, or put the same credits somewhere else in the world.

---

### Slot label

The `Tacview Slot Label` prefab is the table's label for the aircraft in focus slot 1 or 2, wherever you put it: in a cockpit, on a wall or beside the table. It has the same lines, colours and bars as the label on the table, and follows each viewer's label preferences the same way. Give it the table's `TV_Player` as **Player** and pick the **Slot**. It hides while the slot is empty or has a weapon in it, and when the table shows no label for that aircraft. Scale and turn the object to place it: it doesn't follow the table's text size or face the viewer.

## Saving recordings

A `TV_SavedRecordings` keeps a named list of each player's saved recordings, so they keep them between sessions. Saving works like an image editor's. Point its **Controls** at the table's `TV_PlaybackControls`, and the controls' **Saved Recordings** back at it. It needs a `TV_CompactReader` on the same object. The `Tacview Table` prefab has it set up.

* **Sorting:** by date recorded, name, size, the author who recorded it, duration or when each was last saved, each either way round. Saving over one counts as saving it last, and so does copying one. The viewer's choice is saved in their player data.
* The storage text is white, yellow from 60% full, orange from 80% and red from 95%. Its colours are on the `TV_SavedRecordings`.
* **Save** writes what's on the table over your recording it was loaded from, such as a trimmed version of it. For anything else, it's Save As.
* **Save As** asks for a name, up to 32 characters, and saves what's in the preview, trimmed. Without a preview, it's your new recording, whole, as soon as you've stopped it, or else the recording shared with everyone. The window says which, and has a button for the other. If you already have a recording with that name, it asks before replacing it. Recordings are saved in the compact format, about 27 KB per 10 minutes of 4 jets.
* **Save on a recording panel** saves your new recording, as soon as you've stopped it. The table's panel opens Save As with it. A panel without **Asks For Name**, such as the one in the `Tacview` prefab, saves it whole straight away, named after the date. The panel says so if it doesn't fit.
* **Export on a recording panel** writes your last recording, whole, to the log for the converter, saved or not. An export counts as saving it, so recording over it doesn't ask.
* **Load** opens the selected recording, yours or another player's, in the preview, where it can be trimmed, played for everyone, exported, or saved again.
* **Delete** removes your selected recording. It asks first.
* **Copy to Mine** adds another player's selected recording to your list, byte for byte, still naming who recorded it, with a number after its name if you have one called that. It works while they're in the instance.

Each row shows the name, when it was recorded, how long it is, and its size on the right. Selecting one shows more beside the list: who recorded it, how many aircraft and kills, and every pilot who flew in it.

Recordings are saved in a player object. Each player has 100,000 bytes of player object data in a world, shared with everything else the world saves there, and **Max Player Object Bytes** is how much of it recordings may use, 50,000 by default. A recording that doesn't fit isn't saved; the status says how big it is and the most room left. The build fails if the budget is over 100,000 bytes, or the store can't persist.

The `Tacview Player Object` prefab is the store, and building adds it to a scene that has none. To use a player object of your own instead, put one `TV_RecordingStore` on an object in it, with a `VRCEnablePersistence` on the same object. Recordings saved in player data by versions before this aren't read any more.

The UI is optional: a scroll view's content and a row template for the list, a details text with a second `TV_CompactReader` for it, texts for the owner, the storage used and the status, buttons on `_Save`, `_SaveAs`, `_Load`, `_Delete` and `_Copy`, `_PreviousOwner` and `_NextOwner` to pick whose recordings to show, a Save As window with a `TMP_InputField` and buttons on `_SaveAsConfirm` and `_SaveAsCancel`, and a confirmation window with buttons on `_ModalConfirm` and `_ModalCancel`.

### Loading from a URL

The converter writes a `.jstc` file next to each `.zip.acmi`: the recording in the compact format, about 21 KB per 10 minutes of 4 jets. Host it somewhere VRChat loads strings from, and a `TV_UrlLoader` (with a `TV_CompactReader` on the same object) loads it onto the table's preview: from a `VRCUrlInputField` on `_LoadFromField`, from its preset URLs with `LoadPreset`, or with `LoadUrl`. From the preview it can be played for everyone or saved like any other.

### Recordings from other games

The converter also turns an ACMI file (`.zip.acmi`, `.txt.acmi`, `.acmi`) from any game into a `.jstc` file for the table. Drop it on `JetSimTacview.exe`, which writes the `.jstc` beside it, or on [tacview.kat.software](https://tacview.kat.software).

* It has the aircraft that move, every ground vehicle and ship that isn't a static object, with their pilots, speed, health and fuel when the game gives them, and missiles, rockets, bombs, gunfire, flares, chaff and kills. Parked aircraft are left out unless nothing flies.
* A type gets the model of its name in the model databases, such as `FA-18C_hornet`; a name matches in any case and without spaces or punctuation, or up to a space or a mark, so `F-16C_50` finds `F-16C`. The others get the model of their object type, as in Tacview: `Air+Rotorcraft` a helicopter, `Ground+AntiAircraft` an anti-aircraft vehicle, `Sea+Watercraft` a ship. Only a type with neither gets the fallback model.
* [JetSim - Tacview Models](https://github.com/kat-software/JetSim-Tacview-Models) adds Tacview's public database and 3D models, so most aircraft are drawn as what they are, and the object types get Tacview's own fallback models. Pick its groups in the **Table Models** window. It's a separate package because the models are GPL-3.0; read its README before you upload a world with them.
* The fight is put around the world's origin. A fight much bigger than the map makes the map smaller on the table, so all of it fits.
* Most games don't say who fired what or who shot down whom, so the converter works it out from what was closest.
* Tacview 1.x files and 7z archives have to be saved again in Tacview as `.zip.acmi`. Files from DCS servers that scramble positions (`PlaybackDelay`) can't be read.

---

## Exporting a recording

Exporting writes a recording to the VRChat log as `[JetSimTacview]` lines, a few at a time over the next couple of seconds. Wait until it's done before leaving the world. Saving your own new recording exports it at full quality by itself, since a save slot only has room for the compact version. Otherwise a recording isn't exported until you ask:

* **Your own recording, at full quality:** call `ExportLastRecording(trimStart, trimEnd)` on the `TV_Recorder`, or use the playback controls' export button in the preview. It has every recorded frame, bullet and hit, at full precision, and everything else the recorder knows. The converter cuts it to the trim times.
* **A shared recording:** the playback controls' export button outside the preview exports the recording everyone is watching, in the compact format, so it's within about 3 m and 2.5° of the original, with bullets made up from when each gun fired. `ExportCompact(data, recordingId)` exports any compact recording.

* **A saved recording:** load it into the preview, then use the export button. It's exported in the compact format, trimmed if you trimmed it.

Trimmed, shared and saved exports get `-trimmed`, `-shared` and `-saved` after their file names, so they don't overwrite the full one. A compact export names who recorded it as the Tacview file's author.

The converter turns those lines into a `.zip.acmi` file Tacview opens. The easiest way is [tacview.kat.software](https://tacview.kat.software), which reads the log in your browser and doesn't upload it. Or download `JetSimTacview-<version>.exe` from the [latest release](https://github.com/kat-software/JetSim-Tacview/releases/latest) and double-click it after you leave VRChat. It needs nothing else installed.

Without arguments it reads the newest log in `%USERPROFILE%\AppData\LocalLow\VRChat\VRChat` and writes its files into the folder it runs from. You can also drop logs and ACMI files on it. From a terminal, pass a log path to read another log (the Unity Editor's `Editor.log` works too), and `--out <folder>` to write somewhere else:

```powershell
.\JetSimTacview.exe "$env:LOCALAPPDATA\Unity\Editor\Editor.log" --out "$env:USERPROFILE\Documents\Tacview"
```

To run it from source instead, install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and run `dotnet run --project Tools/KatSoftware.JetSim.Tacview.Converter`.

The exe isn't signed, so Windows can block it, as Smart App Control does. The website still works then. `Tools/KatSoftware.JetSim.Tacview.Converter.Web` is the same converter as WebAssembly, which the website runs. `dotnet publish -c Release` puts what it needs in `wwwroot/_framework`.

If the world uses a floating origin, drag its anchor into **Origin Anchor** on the `TV_Recorder`, so recordings don't jump when the origin moves.

### Bullets

`TV_ParticleBulletSource` records guns that fire particles, in any flight system. It records only when each bullet spawns and where it hits, and the converter works out the flight in between. Put one on each vehicle:

* **Gun Particles**: the particle systems that show every player the vehicle's bullets. Don't add a second system that fires the same bullets for one player, or that player records them twice. With SaccFlight, leave it empty and it fills in `GunParticle_other` on build. That's the tracer system that plays for everyone, the pilot included; `GunParticle_pilot` only fires for the pilot.
* **Hit Particles**: death sub-emitters, which show where bullets hit vehicles. With SaccFlight, that's the `hit` system under `GunParticle_other`, also filled in on build.
* **Record Every Nth Bullet**: 4 by default, like tracers in an ammo belt.

Shared and saved recordings store when each gun fired instead of every bullet, and the table makes the tracers up from that, for about half the size of a gunfight. Angled guns and turrets need no setup. To store every recorded bullet instead, set **Bullet Detail** on the `TV_CompactWriter` to All. The log export always has every recorded bullet and hit.

For a gun that already sends collision messages, add `TV_BulletHitRelay` and point it at the bullet source. It records that gun's bullets hitting vehicles. With SaccFlight, it's added to `GunParticle_pilot` on build. Don't turn collision messages on for a gun that doesn't send them already: flight systems like SaccFlight would apply the damage twice.

On build, each gun gets a `TacviewBulletMarkers` child: a Birth sub-emitter that spawns one invisible marker per recorded bullet. The source reads those few markers instead of every live bullet. The markers don't render or collide, so the guns look and play the same. Hits on terrain and buildings come from a few raycasts along each new bullet's path, so they need no setup.

---

## Credits

* **Missile, AGM and bomb models:** [SaccFlightAndVehicles](https://github.com/Sacchan-VRC/SaccFlightAndVehicles) by Sacchan-VRC, MIT License.
* **Icons:** [Lucide](https://lucide.dev) by Lucide Icons and Contributors (ISC License, with some from Feather by Cole Bemis, MIT License), [Tabler Icons](https://tabler.io/icons) by Paweł Kuna (MIT License), [Phosphor Icons](https://phosphoricons.com) (MIT License), [Material Icons](https://fonts.google.com/icons) by Google (Apache License 2.0) and [Font Awesome Free](https://fontawesome.com) by Fonticons, Inc. ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)). All were drawn in white at one size and put together in pictures.
* **Sounds:** UI Audio by [Kenney](https://kenney.nl) (CC0). Where every sound is from is in the package, beside them.
* **Made with:** [VR RefAssist](https://github.com/LiveDimensions/VRRefAssist) by LiveDimensions, MIT License.

The licenses are in the package, beside the models and the icons. Exports open in [Tacview](https://www.tacview.net) by Raia Software. This isn't made or endorsed by them.

---

[![GitHub forks](https://img.shields.io/github/forks/kat-software/JetSim-Tacview.svg?style=social&label=Fork)](https://github.com/kat-software/JetSim-Tacview/fork) [![GitHub stars](https://img.shields.io/github/stars/kat-software/JetSim-Tacview.svg?style=social&label=Stars)](https://github.com/kat-software/JetSim-Tacview/stargazers)
