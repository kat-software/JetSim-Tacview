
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

* Cyan Player Object Pool [VCC](https://cyanlaser.github.io/CyanPlayerObjectPool/), [GitHub](https://github.com/CyanLaser/CyanPlayerObjectPool)
* VRRefAssist [VCC](https://livedimensions.github.io/VRRefAssist/), [GitHub](https://github.com/LiveDimensions/VRRefAssist).
* JetSim - Common [VCC](https://kitkat4191.github.io/JetSim-VCC-Listing/), [GitHub](https://github.com/kat-software/JetSim-Common).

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
* Paste this link: `https://github.com/kat-software/JetSim-Tacview.git`
* Click `Add` on the right side of the link input field

### Option 3: `.unitypackage`

* Download the `.unitypackage` from the [latest release](https://github.com/kat-software/JetSim-Tacview/releases/latest)
* Drag the `.unitypackage` from your downloads folder to the `Project` tab in your open Unity project

---

## Recording

Call `StartNewRecording` and `StopRecording` on the `TV_Recorder`, for example from UI buttons. A recording also stops by itself after **Max Recording Minutes**.

Each `SaccAirVehicleRecorder` adds itself to its SaccEntity's extensions on build. SaccFlight then tells it when a pilot climbs in, when the aircraft takes off, lands or is shot down, and who shot it down. These show up in Tacview as pilot names and as TakenOff, Landed and Destroyed events. A kill also gets a message naming both aircraft, since ACMI has no killer field.

Vehicles in the scene are found on build. Call `RegisterVehicle` for one spawned later; it joins from the next recording on. For another vehicle system, subclass `TV_VehicleRecorder` and call `RecordPilot`, `RecordTakeOff`, `RecordLanding` and `RecordDestroyed` from its events.

---

## Exporting a recording

When a recording stops, the recorder writes it to the VRChat log as `[JetSimTacview]` lines, a few at a time over the next couple of seconds. Wait until it's done before leaving the world.

The converter turns those lines into a `.zip.acmi` file Tacview opens. Download `JetSimTacview-<version>.exe` from the [latest release](https://github.com/kat-software/JetSim-Tacview/releases/latest) and double-click it after you leave VRChat. It needs nothing else installed.

Without arguments it reads the newest log in `%USERPROFILE%\AppData\LocalLow\VRChat\VRChat` and writes one file per recording into the folder it runs from. From a terminal, pass a log path to read another log (the Unity Editor's `Editor.log` works too), and `--out <folder>` to write somewhere else:

```powershell
.\JetSimTacview.exe "$env:LOCALAPPDATA\Unity\Editor\Editor.log" --out "$env:USERPROFILE\Documents\Tacview"
```

To run it from source instead, install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and run `dotnet run --project Tools/KatSoftware.JetSim.Tacview.Converter`.

If the world uses a floating origin, drag its anchor into **Origin Anchor** on the `TV_Recorder`, so recordings don't jump when the origin moves.

### Bullets

Each vehicle's `SF_EventCapture` records only when its bullets spawn and where they hit. The converter works out the flight in between. Set it up per vehicle:

* **Gun Particles**: `GunParticle_pilot` and `GunParticle_other`.
* **Hit Particles**: the `hit` death sub-emitter under `GunParticle_other`. It shows where other players' bullets hit vehicles.
* **Record Every Nth Bullet**: 4 by default, like tracers in an ammo belt.

On build, each gun gets a `TacviewBulletMarkers` child: a Birth sub-emitter that spawns one invisible marker per recorded bullet. The capture reads those few markers instead of every live bullet. The markers don't render or collide, so the guns look and play the same.
* Add `SF_BulletHitRelay` to `GunParticle_pilot` and point it at the capture. It records your own bullets hitting vehicles.

Hits on terrain and buildings come from a few raycasts along each new bullet's path, so they need no setup. Don't turn on collision messages for `GunParticle_other`: SaccFlight vehicles would take damage from them twice.

---

[![GitHub forks](https://img.shields.io/github/forks/kat-software/JetSim-Tacview.svg?style=social&label=Fork)](https://github.com/kat-software/JetSim-Tacview/fork) [![GitHub stars](https://img.shields.io/github/stars/kat-software/JetSim-Tacview.svg?style=social&label=Stars)](https://github.com/kat-software/JetSim-Tacview/stargazers)
