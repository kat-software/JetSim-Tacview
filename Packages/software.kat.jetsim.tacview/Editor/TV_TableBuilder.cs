using System;
using System.Collections.Generic;

using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

using UdonSharp;
using UdonSharpEditor;
using VRC.SDK3.Components;
using VRC.Udon;

using KatSoftware.JetSim.Tacview.Runtime;

using Object = UnityEngine.Object;

namespace KatSoftware.JetSim.Tacview.Editor
{
    /// <summary>
    /// Builds the Tacview Table prefab: the table and its map root, the player and its templates, the playback controls,
    /// the shared recording, saved recordings and the URL loader, with a world-space UI wired to all of them.
    /// </summary>
    /// <remarks>
    /// The prefab is made from code so it stays in step with the behaviours. It's built in a preview scene, so the open
    /// scene isn't touched, even an untitled one. Build it in the oldest Unity the package supports, so it serializes for
    /// that version.
    /// </remarks>
    internal static class TV_TableBuilder
    {
        private const string _FOLDER = "Packages/software.kat.jetsim.tacview/Prefabs/";
        public const string _PREFAB_PATH = _FOLDER + "Tacview Table.prefab";
        private const string _UI_MATERIAL = "Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat";
        private const int _UI_LAYER = 17; // As the Tacview prefab's menu, so players' hands reach it.
        private const float _UI_SCALE = 0.0005f; // Half a millimetre a pixel.
        private const int _PICKUP_LAYER = 13;
        private const int _EFFECT_QUEUE = 2998; // As the labels' panels: over the trails and lines, and before any UI, which covers what's behind it.
        private const int _TEXT_QUEUE = 2999;
        private const int _ZONE_LAYER = 2; // Ignore Raycast, so it isn't in the way of hands and lasers.
        private const float _HANDLE_WIDTH = 14f; // A slider's handle. Its middle slides between half of it in from each end.
        private const float _VIEW_RADIUS = 10f; // Metres, the table's. The zone and the tablet's home are built for it, and follow it at runtime.

        private static readonly List<Selectable> _locked = new List<Selectable>();
        private static Scene _scene; // Where it builds.

        [MenuItem("KatSoftware/JetSim/Tacview/Rebuild Table Prefab", priority = 200)]
        public static void Build()
        {
            // A preview scene, since Unity won't open a scene beside an untitled one.
            _scene = EditorSceneManager.NewPreviewScene();
            _locked.Clear();
            try
            {
                GameObject root = BuildTable();
                PrefabUtility.SaveAsPrefabAsset(root, _PREFAB_PATH);
                if (!AssetDatabase.LoadAssetAtPath<GameObject>(_FOLDER + "Tacview Player Object.prefab"))
                    PrefabUtility.SaveAsPrefabAsset(MakePlayerObject(), _FOLDER + "Tacview Player Object.prefab");
                Debug.Log("[Tacview] Built " + _PREFAB_PATH);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(_scene);
                _scene = default;
            }
        }

        private static GameObject BuildTable()
        {
            GameObject root = Make("Tacview Table", null);

            // The table, and the map root on it, where the world creator puts their map model.
            GameObject tableObject = Make("Table", root.transform);
            tableObject.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            var table = Add<TV_Table>(tableObject);
            GameObject map = Make("Map", tableObject.transform);
            GameObject mapContent = Make("Map Content", map.transform);
            mapContent.transform.localScale = Vector3.one / 12500f;
            Set(table, ("mapRoot", map.transform), ("mapContent", mapContent.transform), ("scale", 12500f), ("mapHalfSize", new Vector2(10000f, 10000f)), ("viewRadius", _VIEW_RADIUS));

            // The player, with the things it copies for each vehicle, missile, explosion and tracer system.
            GameObject playerObject = Make("Player", root.transform);
            var player = Add<TV_Player>(playerObject);
            GameObject templates = Make("Templates", playerObject.transform);
            Material modelMaterial = MakeMaterial("TV_Model", "KatSoftware/JetSim/Tacview/Fade", new Color(0.85f, 0.88f, 0.9f, 1f));
            modelMaterial.enableInstancing = true;
            Material explosionMaterial = MakeMaterial("TV_Explosion", "KatSoftware/JetSim/Tacview/Fade", new Color(1f, 0.55f, 0.1f, 1f));
            explosionMaterial.enableInstancing = true;
            explosionMaterial.renderQueue = _EFFECT_QUEUE; // Over the trails and lines.
            explosionMaterial.SetFloat("_ZWrite", 0f); // It would hide what's in it.
            explosionMaterial.SetFloat("_Behind", 1f);
            explosionMaterial.SetFloat("_StencilPass", 0f);
            GameObject fallback = Template(Model("Fallback Model", "SF-1.fbx", templates.transform, modelMaterial), Vector3.one);
            GameObject missile = Template(Model("Missile Model", "AAM.fbx", templates.transform, modelMaterial), Vector3.one);
            GameObject groundMissile = Template(Model("Ground Missile Model", "AGM.fbx", templates.transform, modelMaterial), Vector3.one);
            GameObject bomb = Template(Model("Bomb Model", "Bomb.fbx", templates.transform, modelMaterial), Vector3.one);
            GameObject explosion = Template(Primitive("Explosion", "Sphere.fbx", templates.transform,
                explosionMaterial), Vector3.one);
            GameObject label = MakeLabel(templates.transform);
            GameObject ribbon = MakeRibbon(templates.transform);
            GameObject weaponTrail = MakeWeaponTrail(templates.transform);
            GameObject lines = MakeLines(templates.transform);
            GameObject outline = MakeOutline(templates.transform);
            ParticleSystem flares = MakeDecoys("Flares", templates.transform, 0.014f, new Color(1f, 0.7f, 0.25f, 1f));
            ParticleSystem chaff = MakeDecoys("Chaff", templates.transform, 0.01f, new Color(0.85f, 0.9f, 1f, 0.8f));
            ParticleSystem tracers = Tracers(templates.transform);
            GameObject feed = Make("Kill Feed", root.transform);
            feed.transform.localPosition = new Vector3(0f, 1.35f, 0.85f);
            var feedText = feed.AddComponent<TextMeshPro>();
            feedText.fontSize = 0.6f;
            feedText.fontSharedMaterial = TextMaterial(feedText);
            feedText.alignment = TextAlignmentOptions.Bottom;
            feedText.rectTransform.sizeDelta = new Vector2(1.6f, 0.4f);
            Set(player, ("table", table), ("fallbackModel", fallback), ("labelPrefab", label), ("labelHeight", 0.015f), ("explosionPrefab", explosion),
                ("tracerPrefab", tracers), ("missileModel", missile), ("groundMissileModel", groundMissile), ("bombModel", bomb), ("ribbonPrefab", ribbon), ("weaponTrailPrefab", weaponTrail), ("linesPrefab", lines), ("outlinePrefab", outline), ("mapRimMaterial", RimMaterial()), ("flarePrefab", flares), ("chaffPrefab", chaff), ("killFeedText", feedText));

            // Encoding, sharing, saving and loading.
            GameObject writerObject = Make("Compact Writer", root.transform);
            Add<TV_CompactWriter>(writerObject);
            GameObject shareObject = Make("Shared Recording", root.transform);
            var share = Add<TV_SharedRecording>(shareObject);
            Add<TV_CompactReader>(shareObject);
            Add<TV_RecordingChunk>(Make("Chunk", shareObject.transform));
            GameObject savedObject = Make("Saved Recordings", root.transform);
            var saved = Add<TV_SavedRecordings>(savedObject);
            Add<TV_CompactReader>(savedObject);
            var detailsReader = Add<TV_CompactReader>(Make("Details Reader", savedObject.transform));
            GameObject urlObject = Make("URL Loader", root.transform);
            var loader = Add<TV_UrlLoader>(urlObject);
            Add<TV_CompactReader>(urlObject);
            GameObject controlsObject = Make("Controls", root.transform);
            var controls = Add<TV_PlaybackControls>(controlsObject);

            var preferences = Add<TV_Preferences>(Make("Preferences", root.transform));
            Set(preferences, ("player", player), ("controls", controls));

            GameObject canvas = BuildUI(root.transform, controls, saved, loader, preferences);

            // Around the table. Away from it, the table does nothing, and the UI is off until someone comes.
            GameObject zoneObject = Make("Zone", root.transform);
            zoneObject.layer = _ZONE_LAYER;
            zoneObject.transform.localPosition = new Vector3(0f, 0.9f, 0f); // The table's middle.
            var zoneCollider = zoneObject.AddComponent<SphereCollider>();
            zoneCollider.isTrigger = true;
            zoneCollider.radius = _VIEW_RADIUS * 1.5f; // As TV_TableZone makes it from the table's view radius.
            var zone = Add<TV_TableZone>(zoneObject);
            Set(zone, ("zone", zoneCollider), ("controls", controls));
            BuildTablet(root.transform, canvas.transform, zoneObject.transform, controls, preferences);
            BuildKeybinds(root.transform, canvas, controls, player, preferences, saved, loader);
            canvas.SetActive(false);
            Set(share, ("controls", controls));
            Set(saved, ("controls", controls), ("detailsReader", detailsReader));
            Set(loader, ("controls", controls));
            Set(controls, ("player", player), ("share", share), ("savedRecordings", saved), ("zone", zone), ("uiRoot", canvas));
            SetArray(controls, "lockedSelectables", _locked);
            AvoidAlerts(root);
            return root;
        }

        #region UI

        private static GameObject BuildUI(Transform root, TV_PlaybackControls controls, TV_SavedRecordings saved, TV_UrlLoader loader, TV_Preferences preferences)
        {
            // One canvas: playback on the left, saving and loading on the right.
            GameObject canvasObject = Make("Table UI", root, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(VRCUiShape));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var canvasRect = (RectTransform)canvasObject.transform;
            canvasRect.sizeDelta = new Vector2(1500f, 700f);
            canvasRect.localScale = Vector3.one * _UI_SCALE;
            MakeImage(canvasObject.transform, "Background", 0f, 0f, 1500f, 700f, new Color(0.08f, 0.09f, 0.1f, 0.92f));

            Transform c = canvasObject.transform;
            UdonBehaviour playback = Udon(controls);

            TextMeshProUGUI time = MakeText(c, "Time", "0:00 / 0:00", 20f, 20f, 220f, 40f, 30f);
            TextMeshProUGUI speed = MakeText(c, "Speed", "100%", 250f, 20f, 100f, 40f, 30f);
            GameObject lockedText = MakeText(c, "Locked Indicator", "Locked", 370f, 20f, 140f, 40f, 26f).gameObject;
            GameObject unlockedText = MakeText(c, "Unlocked Indicator", "Unlocked", 370f, 20f, 140f, 40f, 26f).gameObject;
            GameObject previewText = MakeText(c, "Preview Indicator", "Preview: only you see this", 510f, 20f, 250f, 40f, 22f).gameObject;
            GameObject liveText = MakeText(c, "Live Indicator", "<color=#FF5A4D>Live:</color> only you see this", 510f, 20f, 250f, 40f, 22f).gameObject;
            liveText.SetActive(false);

            Slider timeline = MakeSlider(c, "Timeline", 20f, 70f, 740f, 30f, playback, "_OnTimelineChanged", true);
            _locked.Add(timeline);
            var marks = (RectTransform)Make("Marks", timeline.transform, typeof(RectTransform)).transform;
            Stretch(marks);
            // Where the handle's middle goes, so a mark is under it at that time.
            marks.offsetMin = new Vector2(_HANDLE_WIDTH * 0.5f, 0f);
            marks.offsetMax = new Vector2(-_HANDLE_WIDTH * 0.5f, 0f);
            RectTransform timelineBefore = Shade(marks, "Cut Before");
            RectTransform timelineAfter = Shade(marks, "Cut After");
            BuildWeaponMarks(marks, controls);
            GameObject killMark = Mark(marks, "Kill Mark", new Color(0.95f, 0.25f, 0.2f, 1f));
            GameObject takeOffMark = Mark(marks, "Take-off Mark", new Color(0.3f, 0.8f, 0.4f, 1f));
            GameObject landingMark = Mark(marks, "Landing Mark", new Color(0.3f, 0.6f, 0.95f, 1f));

            var trimHandles = Make("Trim", c, typeof(RectTransform));
            Stretch((RectTransform)trimHandles.transform);
            // One bar with two sliders on it, each only taking its own handle.
            // Under the timeline and as wide. Its track is where the timeline's handle goes, so a trim handle's middle is
            // right under the playback handle's at the same time.
            Image trimBar = MakeImage(trimHandles.transform, "Trim Bar", 20f, 104f, 740f, 34f, new Color(0.18f, 0.2f, 0.22f, 1f));
            trimBar.raycastTarget = false;
            var track = (RectTransform)Make("Track", trimBar.transform, typeof(RectTransform)).transform;
            Stretch(track);
            track.offsetMin = new Vector2(_HANDLE_WIDTH * 0.5f, 0f);
            track.offsetMax = new Vector2(-_HANDLE_WIDTH * 0.5f, 0f);
            Image kept = MakeImage(track, "Kept", 0f, 0f, 0f, 0f, new Color(0.95f, 0.72f, 0.2f, 0.55f));
            Stretch(kept.rectTransform);
            kept.raycastTarget = false;
            RectTransform barBefore = Shade(track, "Cut Before");
            RectTransform barAfter = Shade(track, "Cut After");
            Slider trimStart = TrimSlider(track, "Trim Start", playback, true);
            Slider trimEnd = TrimSlider(track, "Trim End", playback, false);
            TextMeshProUGUI trimText = MakeText(trimHandles.transform, "Trim Text", "", 20f, 144f, 740f, 30f, 22f);

            string[] firstRow = { "Restart", "-10", "Play / Pause", "+10", "Slower", "Faster", "Previous Kill", "Next Kill" };
            string[] firstEvents = { "_Restart", "_Back10", "_TogglePlay", "_Forward10", "_Slower", "_Faster", "_PreviousKill", "_NextKill" };
            for (int i = 0; i < firstRow.Length; i++) _locked.Add(MakeButton(c, firstRow[i], 20f + i * (654f / 7f), 210f, 86f, 56f, playback, firstEvents[i]));
            Button shown = MakeButton(c, "Show / Hide", 20f, 280f, 115f, 56f, playback, "_ToggleShown");
            Button lockButton = MakeButton(c, "Lock / Unlock", 145f, 280f, 115f, 56f, playback, "_ToggleLock");
            Button live = MakeButton(c, "Live", 270f, 280f, 115f, 56f, playback, "_ToggleLive");
            Button preview = MakeButton(c, "Preview", 395f, 280f, 115f, 56f, playback, "_TogglePreview");
            Button playForEveryone = MakeButton(c, "Play for Everyone", 520f, 280f, 115f, 56f, playback, "_PlayForEveryone");
            Button export = MakeButton(c, "Export to Log", 645f, 280f, 115f, 56f, playback, "_ExportToLog");
            _locked.Add(shown);
            _locked.Add(playForEveryone);

            TextMeshProUGUI status = MakeText(c, "Status", "", 20f, 350f, 740f, 40f, 24f);
            GameObject progress = Make("Progress", c, typeof(RectTransform));
            Stretch((RectTransform)progress.transform);
            TextMeshProUGUI progressText = MakeText(progress.transform, "Progress Text", "", 20f, 400f, 740f, 30f, 22f);
            Slider progressBar = MakeSlider(progress.transform, "Progress Bar", 20f, 434f, 740f, 22f, null, null, false);

            MakeText(c, "Zoom Label", "Zoom", 20f, 480f, 80f, 40f, 26f);
            Slider zoom = MakeSlider(c, "Zoom", 100f, 485f, 190f, 30f, playback, "_OnZoomChanged", true);
            TextMeshProUGUI zoomText = MakeText(c, "Zoom Text", "100%", 296f, 480f, 66f, 40f, 20f);
            Button slot0 = SlotButton(c, "Slot 1", "None", 368f, playback, "_OpenSlot0");
            Button slot1 = SlotButton(c, "Slot 2", "None", 486f, playback, "_OpenSlot1");
            Button followHeight = MakeButton(c, "Follow Height", 604f, 476f, 156f, 48f, playback, "_ToggleFollowHeight");
            Set(controls, ("slot0Button", slot0), ("slot0Text", slot0.GetComponentInChildren<TextMeshProUGUI>()), ("slot1Button", slot1), ("slot1Text", slot1.GetComponentInChildren<TextMeshProUGUI>()));

            Set(controls, ("timeline", timeline), ("timeText", time), ("speedText", speed), ("zoomSlider", zoom), ("zoomText", zoomText), ("followHeightText", followHeight.GetComponentInChildren<TextMeshProUGUI>()), ("lockedIndicator", lockedText), ("unlockedIndicator", unlockedText),
                ("lockButton", lockButton), ("previewIndicator", previewText), ("liveIndicator", liveText), ("liveText", live.GetComponentInChildren<TextMeshProUGUI>()), ("previewButton", preview), ("trimStartSlider", trimStart), ("trimEndSlider", trimEnd),
                ("trimHandles", trimHandles), ("trimKept", kept.rectTransform), ("trimText", trimText), ("playForEveryoneButton", playForEveryone), ("statusText", status),
                ("marksRoot", marks), ("killMark", killMark), ("takeOffMark", takeOffMark), ("landingMark", landingMark), ("exportButton", export),
                ("progressBar", progressBar), ("progressRoot", progress), ("progressText", progressText));

            Set(controls, ("preferences", preferences));
            SetArray(controls, "trimShadesBefore", new List<RectTransform> { timelineBefore, barBefore });
            SetArray(controls, "trimShadesAfter", new List<RectTransform> { timelineAfter, barAfter });

            TV_RecordingPanel recording = BuildRecordingPanel(Make("Recording", c, typeof(RectTransform)), 20f, 534f);
            Set(recording, ("asksForName", true), ("savedRecordings", saved));

            // Saved recordings: whose, a scrolling list of them beside the selected one's details, and what to do with it.
            UdonBehaviour saving = Udon(saved);
            TextMeshProUGUI owner = MakeText(c, "Owner", "Your recordings", 790f, 20f, 310f, 40f, 28f);
            MakeButton(c, "Preferences", 1300f, 16f, 180f, 44f, Udon(preferences), "_Open");
            MakeButton(c, "< Player", 790f, 64f, 190f, 44f, saving, "_PreviousOwner");
            MakeButton(c, "Player >", 990f, 64f, 190f, 44f, saving, "_NextOwner");
            RectTransform listContent = MakeList(c, "Recordings", 790f, 116f, 380f, 330f);
            TV_SavedRecordingRow row = MakeRow(listContent, saved);
            MakeImage(c, "Details Background", 1180f, 116f, 300f, 330f, new Color(0.11f, 0.12f, 0.14f, 1f)).raycastTarget = false;
            TextMeshProUGUI details = MakeText(c, "Details", "", 1192f, 124f, 276f, 314f, 20f);
            details.alignment = TextAlignmentOptions.TopLeft;
            details.enableWordWrapping = true;
            BuildDetailsProgress(c, saved);
            Button save = MakeButton(c, "Save", 790f, 454f, 130f, 48f, saving, "_Save");
            Button saveAs = MakeButton(c, "Save As…", 926f, 454f, 130f, 48f, saving, "_SaveAs");
            Button load = MakeButton(c, "Load", 1062f, 454f, 130f, 48f, saving, "_Load");
            Button delete = MakeButton(c, "Delete", 1198f, 454f, 130f, 48f, saving, "_Delete");
            Button copy = MakeButton(c, "Copy to Mine", 1334f, 454f, 146f, 48f, saving, "_Copy");
            TextMeshProUGUI storage = MakeText(c, "Storage", "", 790f, 510f, 690f, 34f, 20f);
            TextMeshProUGUI saveStatus = MakeText(c, "Save Status", "", 790f, 544f, 690f, 48f, 20f);
            Set(saved, ("ownerText", owner), ("listContent", listContent), ("rowTemplate", row), ("detailsText", details), ("storageText", storage),
                ("statusText", saveStatus), ("saveButton", save), ("saveAsButton", saveAs), ("loadButton", load), ("deleteButton", delete), ("copyButton", copy));

            // A recording from a URL: the converter's .jstc file, hosted somewhere VRChat loads strings from.
            UdonBehaviour loading = Udon(loader);
            VRCUrlInputField url = MakeUrlField(c, "URL", 790f, 600f, 560f, 44f, loading);
            MakeButton(c, "Load URL", 1360f, 600f, 120f, 44f, loading, "_LoadFromField");
            TextMeshProUGUI urlStatus = MakeText(c, "URL Status", "", 790f, 648f, 690f, 40f, 20f);
            Set(loader, ("urlField", url), ("statusText", urlStatus));
            BuildSpinner(c, loader);

            BuildSorting(c, saved, 1500f, 700f);

            // Last, so it covers everything else while it asks.
            MakeSaveAs(c, saved, saving, 1500f, 700f);
            MakeModal(c, saved, saving, 1500f, 700f);
            BuildGraph(c, root.GetComponentInChildren<TV_Player>(true), controls, 1500f, 700f);
            BuildFocusPicker(c, controls, 1500f, 700f); // Over the graph, which has the slots' buttons too.
            BuildPreferences(c, preferences, 1500f, 700f);
            TV_UIFeedback feedback = AddFeedback(canvasObject);
            Set(preferences, ("feedback", feedback));
            Set(saved, ("feedback", feedback));
            TV_UIIcons icons = AddIcons(canvasObject);
            AddDimming(canvasObject);
            AddHighlight(canvasObject);
            Set(preferences, ("icons", icons));
            ShowWithIcons(controls, canvasObject);

            foreach (Transform t in canvasObject.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = _UI_LAYER;
            return canvasObject;
        }

        /// <summary>The marks for shooting, missiles and bombs: lower than the others, which are as high as the timeline.</summary>
        public static void BuildWeaponMarks(RectTransform marks, TV_PlaybackControls controls)
        {
            GameObject gun = LowMark(marks, "Gun Mark", new Color(1f, 0.9f, 0.35f, 1f), 0.4f);
            GameObject missile = LowMark(marks, "Missile Mark", new Color(1f, 0.6f, 0.2f, 1f), 0.65f);
            GameObject bomb = LowMark(marks, "Bomb Mark", new Color(0.75f, 0.45f, 1f, 1f), 0.65f);
            Set(controls, ("gunMark", gun), ("missileMark", missile), ("bombMark", bomb));
        }

        private static GameObject LowMark(RectTransform marks, string name, Color color, float height)
        {
            GameObject mark = Mark(marks, name, color);
            ((RectTransform)mark.transform).anchorMax = new Vector2(0f, height);
            return mark;
        }

        /// <summary>A bar under the details' text, while the pilots are being read.</summary>
        public static void BuildDetailsProgress(Transform parent, TV_SavedRecordings saved)
        {
            Slider bar = MakeSlider(parent, "Details Progress", 1192f, 420f, 276f, 14f, null, null, false);
            bar.gameObject.SetActive(false);
            Set(saved, ("detailsProgress", bar));
        }

        /// <summary>Eight dots, each fainter than the one before it, that turn while a URL downloads.</summary>
        public static void BuildSpinner(Transform parent, TV_UrlLoader loader)
        {
            const int dots = 8;
            const float side = 36f;
            GameObject spinner = Make("URL Spinner", parent, typeof(RectTransform));
            var rect = (RectTransform)spinner.transform;
            Place(rect, 1402f, 650f, side, side); // Under Load URL.
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition += new Vector2(side / 2f, -side / 2f);
            for (int i = 0; i < dots; i++)
            {
                Image dot = MakeImage(rect, "Dot", 0f, 0f, 7f, 7f, new Color(1f, 1f, 1f, 1f - i * 0.11f));
                dot.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
                dot.raycastTarget = false;
                RectTransform place = dot.rectTransform;
                place.anchorMin = place.anchorMax = place.pivot = new Vector2(0.5f, 0.5f);
                float angle = i * Mathf.PI * 2f / dots;
                place.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 13f;
            }
            spinner.SetActive(false);
            Set(loader, ("spinner", rect));
        }

        /// <summary>Puts the UI on a tablet: a body around it that can be picked up by its edge, and where that's at home.</summary>
        public static TV_Tablet BuildTablet(Transform root, Transform canvas, Transform tableMiddle, TV_PlaybackControls controls, TV_Preferences preferences)
        {
            const float width = 0.8f;
            const float height = 0.4f;
            const float edge = 0.024f;
            const float depth = 0.03f;
            GameObject home = Make("Tablet Home", root);
            home.transform.localPosition = new Vector3(0f, 1.1f, 0.15f - _VIEW_RADIUS); // Where TV_Tablet puts it, just inside the view.
            home.transform.localRotation = Quaternion.Euler(30f, 0f, 0f);

            GameObject go = Make("Tablet", root, typeof(Rigidbody));
            go.layer = _PICKUP_LAYER;
            go.transform.localPosition = home.transform.localPosition;
            go.transform.localRotation = home.transform.localRotation;
            var body = go.GetComponent<Rigidbody>();
            body.useGravity = false;
            body.isKinematic = true;
            // Only its edge, so lasers and clicks reach the UI.
            foreach (Vector4 side in new[]
            {
                new Vector4((edge - width) / 2f, 0f, edge, height), new Vector4((width - edge) / 2f, 0f, edge, height),
                new Vector4(0f, (edge - height) / 2f, width, edge), new Vector4(0f, (height - edge) / 2f, width, edge),
            })
            {
                var grip = go.AddComponent<BoxCollider>();
                grip.isTrigger = true; // Nobody walks into it.
                grip.center = new Vector3(side.x, side.y, 0f);
                grip.size = new Vector3(side.z, side.w, depth);
            }
            var pickup = go.AddComponent<VRCPickup>();
            pickup.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
            pickup.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.No;
            pickup.proximity = 2f;
            pickup.InteractionText = "Tacview Tablet";
            pickup.allowManipulationWhenEquipped = true;
            var tablet = Add<TV_Tablet>(go);

            GameObject shell = Primitive("Body", "Cube.fbx", go.transform, MakeMaterial("TV_Tablet", "VRChat/Mobile/Standard Lite", new Color(0.07f, 0.075f, 0.085f, 1f)));
            shell.transform.localPosition = new Vector3(0f, 0f, 0.008f);
            shell.transform.localScale = new Vector3(width, height, 0.014f);
            GameObject rim = Primitive("Rim", "Cube.fbx", go.transform, MakeMaterial("TV_TabletEdge", "VRChat/Mobile/Standard Lite", new Color(0.2f, 0.36f, 0.55f, 1f)));
            rim.transform.localPosition = new Vector3(0f, 0f, 0.011f);
            rim.transform.localScale = new Vector3(width + 0.008f, height + 0.008f, 0.006f);

            canvas.SetParent(go.transform, false);
            canvas.localPosition = Vector3.zero;
            canvas.localRotation = Quaternion.identity;
            canvas.localScale = Vector3.one * _UI_SCALE;
            Set(tablet, ("pickup", pickup), ("controls", controls), ("home", home.transform), ("tableMiddle", tableMiddle));
            Set(preferences, ("tablet", tablet));
            return tablet;
        }

        private static readonly string[] _keyActions = { "Play / Pause", "Restart", "Slower", "Faster", "Previous Kill", "Next Kill", "Back 10 Seconds", "Forward 10 Seconds", "Zoom In", "Zoom Out", "Show / Hide", "Lock / Unlock", "Preview", "Follow Height", "Record / Stop", "Save Recording", "Preferences", "Bring / Put Back the Tablet", "Live" };

        /// <summary>The keybinds, and their menu over the preferences.</summary>
        public static TV_Keybinds BuildKeybinds(Transform root, GameObject canvas, TV_PlaybackControls controls, TV_Player player, TV_Preferences preferences, TV_SavedRecordings saved, TV_UrlLoader loader)
        {
            var keybinds = Add<TV_Keybinds>(Make("Keybinds", root));
            UdonBehaviour udon = Udon(keybinds);
            Transform panel = null;
            foreach (Transform t in canvas.GetComponentsInChildren<Transform>(true)) if (t.name == "Preferences Panel") panel = t;
            Button open = MakeButton(panel, "Keybinds", 290f, 14f, 150f, 44f, udon, "_Keybinds");
            open.transform.SetSiblingIndex(panel.Find("Credits Panel").GetSiblingIndex()); // Under the credits, which cover the preferences.

            Vector2 size = ((RectTransform)panel).rect.size;
            Image window = MakeImage(panel, "Keybinds Panel", 0f, 0f, size.x, size.y, new Color(0.14f, 0.15f, 0.17f, 1f)); // Blocks clicks behind it.
            MakeText(window.transform, "Title", "Keybinds", 30f, 14f, 400f, 44f, 30f);
            MakeButton(window.transform, "Back", 600f, 14f, 130f, 44f, udon, "_KeybindsBack");
            TextMeshProUGUI hint = MakeText(window.transform, "Hint", TV_Keybinds._HINT, 30f, 62f, 700f, 34f, 20f);
            OneLine(hint);
            hint.color = new Color(1f, 1f, 1f, 0.7f);
            RectTransform list = MakeList(window.transform, "Keybinds List", 20f, 102f, 720f, size.y - 122f);
            var texts = new List<TextMeshProUGUI>();
            for (int i = 0; i < _keyActions.Length; i++)
            {
                GameObject row = Make(_keyActions[i], list, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                row.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
                row.GetComponent<Image>().color = new Color(0.16f, 0.18f, 0.2f, 1f);
                MakeText(row.transform, "Label", _keyActions[i], 16f, 3f, 330f, 40f, 24f);
                Button key = MakeButton(row.transform, "Key", 350f, 4f, 220f, 38f, udon, "_Bind" + i);
                TextMeshProUGUI text = key.GetComponentInChildren<TextMeshProUGUI>();
                OneLine(text);
                texts.Add(text);
                MakeButton(row.transform, "Unbind", 576f, 4f, 90f, 38f, udon, "_Unbind" + i);
            }
            GameObject reset = Row(list, "Reset Keys", new Color(0.35f, 0.16f, 0.15f, 1f), udon, "_ResetKeys");
            MakeIcon(reset.transform, 10f, 5f, 36f, TV_UIIcons._RESTART);
            TextMeshProUGUI resetText = MakeText(reset.transform, "Label", TV_Keybinds._RESET_LABEL, 54f, 3f, 600f, 40f, 24f);
            BuildKeysAsk(window.transform, keybinds);
            window.gameObject.SetActive(false);

            TV_RecordingPanel recording = canvas.GetComponentInChildren<TV_RecordingPanel>(true);
            Set(keybinds, ("controls", controls), ("player", player), ("preferences", preferences), ("panel", recording), ("tablet", root.GetComponentInChildren<TV_Tablet>(true)),
                ("savedRecordings", saved), ("urlLoader", loader), ("feedback", canvas.GetComponent<TV_UIFeedback>()), ("openButton", open.gameObject), ("window", window.gameObject),
                ("hintText", hint), ("resetText", resetText));
            SetArray(keybinds, "keyTexts", texts);
            SetKeys(keybinds);
            Set(preferences, ("keybinds", keybinds));
            foreach (Transform t in panel.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = canvas.layer;
            AddFeedback(canvas);
            AddIcons(canvas);
            AddDimming(canvas);
            AddHighlight(canvas);
            return keybinds;
        }

        /// <summary>Over the keybinds, asks before a key is taken from another action. A click beside it cancels.</summary>
        public static void BuildKeysAsk(Transform window, TV_Keybinds keybinds)
        {
            UdonBehaviour udon = Udon(keybinds);
            Vector2 size = ((RectTransform)window).rect.size;
            GameObject ask = Make("Keys Ask", window, typeof(RectTransform));
            Place((RectTransform)ask.transform, 0f, 0f, size.x, size.y);
            MakeOutside(ask.transform, size.x, size.y, udon, "_RebindCancel");
            Image panel = MakeImage(ask.transform, "Keys Ask Panel", (size.x - 600f) / 2f, (size.y - 210f) / 2f, 600f, 210f, new Color(0.2f, 0.22f, 0.25f, 1f));
            TextMeshProUGUI text = MakeText(panel.transform, "Question", "", 24f, 16f, 552f, 110f, 24f);
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = true;
            MakeButton(panel.transform, "Cancel", 60f, 138f, 220f, 54f, udon, "_RebindCancel");
            MakeButton(panel.transform, "Rebind", 320f, 138f, 220f, 54f, udon, "_Rebind").GetComponent<Image>().color = new Color(0.22f, 0.42f, 0.62f, 1f);
            ask.SetActive(false);
            Set(keybinds, ("askRoot", ask), ("askText", text));

            var serialized = new SerializedObject(keybinds);
            SerializedProperty names = serialized.FindProperty("actionNames");
            names.arraySize = _keyActions.Length;
            for (int i = 0; i < _keyActions.Length; i++) names.GetArrayElementAtIndex(i).stringValue = _keyActions[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(keybinds);
        }

        /// <summary>Every key of a keyboard and the mouse's side buttons. Not Escape, which cancels, nor the buttons the UI is clicked with.</summary>
        private static void SetKeys(TV_Keybinds keybinds)
        {
            var keys = new List<KeyCode>();
            foreach (KeyCode key in System.Enum.GetValues(typeof(KeyCode)))
            {
                if (key == KeyCode.None || key == KeyCode.Escape || key == KeyCode.Mouse0 || key == KeyCode.Mouse1 || key.ToString().Contains("Joystick") || keys.Contains(key)) continue;
                keys.Add(key);
            }
            var serialized = new SerializedObject(keybinds);
            SerializedProperty codes = serialized.FindProperty("keys");
            SerializedProperty names = serialized.FindProperty("keyNames");
            codes.arraySize = names.arraySize = keys.Count;
            for (int i = 0; i < keys.Count; i++)
            {
                codes.GetArrayElementAtIndex(i).intValue = (int)keys[i];
                names.GetArrayElementAtIndex(i).stringValue = KeyName(keys[i]);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(keybinds);
        }

        private static string KeyName(KeyCode key)
        {
            string name = key.ToString();
            if (name.StartsWith("Alpha")) return name.Substring(5);
            if (name.StartsWith("Keypad")) return "Numpad " + name.Substring(6);
            if (name.StartsWith("Mouse")) return "Mouse " + (int.Parse(name.Substring(5)) + 1);
            switch (key)
            {
                case KeyCode.Return: return "Enter";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
            }
            return System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
        }

        private const float _LIT = 1.9f; // Times as bright, that a button is when it's pointed at.

        /// <summary>
        /// Makes a canvas's buttons clearly brighter while they're pointed at. A tint can only darken, so they're as bright as
        /// that, and tinted down to what they were.
        /// </summary>
        public static void AddHighlight(GameObject canvas)
        {
            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (button.transition != Selectable.Transition.ColorTint || button.colors.normalColor != Color.white || !button.targetGraphic) continue;
                Color color = button.targetGraphic.color;
                float most = Mathf.Max(color.r, color.g, color.b);
                var row = button.GetComponent<TV_SavedRecordingRow>();
                var serialized = row ? new SerializedObject(row) : null;
                if (row)
                {
                    Color selected = serialized.FindProperty("selectedColor").colorValue;
                    most = Mathf.Max(selected.r, selected.g, selected.b);
                }
                float lit = Mathf.Clamp(1f / Mathf.Max(most, 0.01f), 1f, _LIT);
                button.targetGraphic.color = Lit(color, lit);
                if (row)
                {
                    foreach (string name in new[] { "normalColor", "selectedColor" })
                        serialized.FindProperty(name).colorValue = Lit(serialized.FindProperty(name).colorValue, lit);
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    UdonSharpEditorUtility.CopyProxyToUdon(row);
                }
                float normal = 1f / lit;
                ColorBlock colors = button.colors;
                colors.normalColor = new Color(normal, normal, normal, 1f);
                colors.selectedColor = colors.normalColor;
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(normal * 0.75f, normal * 0.75f, normal * 0.75f, 1f);
                colors.disabledColor = new Color(normal * 0.78f, normal * 0.78f, normal * 0.78f, 0.5f);
                button.colors = colors;
            }
        }

        private static Color Lit(Color color, float lit) => new Color(color.r * lit, color.g * lit, color.b * lit, color.a);

        private static Material RimMaterial() => MakeMaterial("TV_MapRim", "KatSoftware/JetSim/Tacview/Map Rim", Color.white);

        private const float _ROW_HEIGHT = 46f;

        /// <summary>A window over the whole UI with the preferences, a row each in a scrolling list.</summary>
        public static void BuildPreferences(Transform parent, TV_Preferences preferences, float width, float height)
        {
            UdonBehaviour udon = Udon(preferences);
            GameObject window = Make("Preferences Window", parent, typeof(RectTransform));
            Place((RectTransform)window.transform, 0f, 0f, width, height);
            MakeOutside(window.transform, width, height, udon, "_Close");
            Image panel = MakeImage(window.transform, "Preferences Panel", (width - 760f) / 2f, 20f, 760f, height - 40f, new Color(0.14f, 0.15f, 0.17f, 1f));
            MakeText(panel.transform, "Title", "Preferences", 30f, 14f, 400f, 44f, 30f);
            MakeButton(panel.transform, "Credits", 450f, 14f, 140f, 44f, udon, "_Credits");
            MakeButton(panel.transform, "Close", 600f, 14f, 130f, 44f, udon, "_Close");
            RectTransform list = MakeList(panel.transform, "Preferences List", 20f, 72f, 720f, height - 132f);
            var checks = new List<GameObject>();

            BuildTableView(list, preferences);
            // The check rows are in the settings' bit order, so their check marks are too.
            HeadingRow(list, "Labels");
            TextMeshProUGUI textSize = StepRow(list, "Text Size", udon, "_TextSmaller", "_TextBigger"); // Over the declutter level, which changes everything under it.
            BuildLabelLooks(list, preferences);
            TextMeshProUGUI level = MenuRow(list, "Declutter", "Declutter Level", udon, "_LevelMenu");
            var levelChecks = new List<GameObject>();
            var levels = new List<GameObject>();
            // Shown in this order, and their checks in the order of the levels' numbers, which has Debrief last.
            string[] levelNames = { "No Labels", "Names Only", "Default", "Debrief", "Custom" };
            string[] levelEvents = { "_LevelNone", "_LevelNames", "_LevelDefault", "_LevelDebrief", "_LevelCustom" };
            var debriefCheck = new List<GameObject>();
            for (int i = 0; i < 5; i++) levels.Add(CheckRow(list, levelNames[i], levelNames[i], 40f, udon, levelEvents[i], i == 3 ? debriefCheck : levelChecks));
            levelChecks.Add(debriefCheck[0]);
            CheckRow(list, "Pilot Name", "Pilot Name", 0f, udon, "_TogglePilot", checks);
            CheckRow(list, "Callsign", "Callsign and Type", 0f, udon, "_ToggleCallsign", checks);
            TextMeshProUGUI speed = MenuRow(list, "Speed", "Speed (knots)", udon, "_SpeedMenu");
            var speeds = new List<GameObject>
            {
                CheckRow(list, "IAS", "Indicated Airspeed (IAS)", 40f, udon, "_ToggleIas", checks),
                CheckRow(list, "CAS", "Calibrated Airspeed (CAS)", 40f, udon, "_ToggleCas", checks),
                CheckRow(list, "TAS", "True Airspeed (TAS)", 40f, udon, "_ToggleTas", checks),
            };
            CheckRow(list, "Mach", "Mach", 0f, udon, "_ToggleMach", checks);
            GameObject altitude = BuildAltitude(list, preferences);
            CheckRow(list, "VS", "Vertical Speed (VS, ft/min)", 0f, udon, "_ToggleVerticalSpeed", checks);
            CheckRow(list, "AoA", "Angle of Attack (AoA, degrees)", 0f, udon, "_ToggleAngleOfAttack", checks);
            CheckRow(list, "G", "G-Force (G)", 0f, udon, "_ToggleGForce", checks);
            CheckRow(list, "TRT", "Turn Rate (TRT, degrees per second)", 0f, udon, "_ToggleTurnRate", checks);
            CheckRow(list, "TRD", "Turn Radius (TRD, ft)", 0f, udon, "_ToggleTurnRadius", checks);
            TextMeshProUGUI energy = MenuRow(list, "Energy", "Energy (ft)", udon, "_EnergyMenu");
            var energies = new List<GameObject>
            {
                CheckRow(list, "KE", "Kinetic Energy (KE)", 40f, udon, "_ToggleKineticEnergy", checks),
                CheckRow(list, "PE", "Potential Energy (PE)", 40f, udon, "_TogglePotentialEnergy", checks),
                CheckRow(list, "SE", "Specific Energy (SE)", 40f, udon, "_ToggleSpecificEnergy", checks),
            };
            TextMeshProUGUI fuel = MenuRow(list, "Fuel", "Fuel", udon, "_FuelMenu");
            var laterChecks = new List<GameObject>(); // Their bits are the last: fuel in percent, HP, fuel in pounds.
            var poundsCheck = new List<GameObject>();
            var fuels = new List<GameObject>
            {
                CheckRow(list, "Fuel Percent", "Percent", 40f, udon, "_ToggleFuelPercent", laterChecks),
                CheckRow(list, "Fuel Pounds", "Pounds (lb)", 40f, udon, "_ToggleFuelPounds", poundsCheck),
            };
            CheckRow(list, "HP", "Health (HP, percent)", 0f, udon, "_ToggleHealth", laterChecks);
            CheckRow(list, "DTB", "Distance to Bandit (nm)", 0f, udon, "_ToggleBanditDistance", checks);
            GameObject advantage = BuildAdvantage(list, preferences);
            HeadingRow(list, "Lines");
            CheckRow(list, "Lift Line", "Lift Vector Line", 0f, udon, "_ToggleLiftLine", checks);
            CheckRow(list, "3-9 Line", "3-9 Line", 0f, udon, "_ToggleWingLine", checks);
            CheckRow(list, "Waterline", "Waterline", 0f, udon, "_ToggleWaterline", checks);
            BuildLineThickness(list, preferences);
            checks.AddRange(laterChecks);
            checks.AddRange(poundsCheck);
            checks.Add(altitude);
            checks.Add(advantage);
            TextMeshProUGUI opacity = StepRow(list, "Trail Opacity", udon, "_TrailsFainter", "_TrailsStronger"); // Nothing to do with the declutter level either.

            // Not labels', and nothing to do with the declutter level.
            var displayChecks = new List<GameObject>();
            BuildTableRows(list, preferences);
            HeadingRow(list, "Aircraft and Weapons");
            TextMeshProUGUI scale = StepRow(list, "Scale", udon, "_ObjectsSmaller", "_ObjectsBigger");
            CheckRow(list, "Outline", "White Outline", 0f, udon, "_ToggleOutline", displayChecks);
            TextMeshProUGUI thickness = StepRow(list, "Outline Thickness", udon, "_OutlineThinner", "_OutlineThicker");

            // For the recording panels too.
            HeadingRow(list, "Interface");
            TextMeshProUGUI iconPack = MenuRow(list, "Icons", "Icons", udon, "_IconsMenu");
            var iconChecks = new List<GameObject>();
            var iconRows = new List<GameObject>();
            for (int i = 0; i < _packNames.Length; i++) iconRows.Add(CheckRow(list, _packNames[i], _packNames[i], 40f, udon, "_Icons" + i, iconChecks));
            TextMeshProUGUI sounds = StepRow(list, "UI Sounds", udon, "_SoundsQuieter", "_SoundsLouder");
            TextMeshProUGUI haptics = StepRow(list, "Haptics Strength", udon, "_HapticsWeaker", "_HapticsStronger");

            BuildShare(list, preferences);
            BuildReset(list, preferences);
            BuildCredits(panel.transform, preferences);
            Set(preferences, ("soundsText", sounds), ("hapticsText", haptics), ("iconsText", iconPack));
            SetArray(preferences, "iconOptions", iconRows);
            SetArray(preferences, "iconChecks", iconChecks);
            SetNames(preferences);
            foreach (GameObject option in iconRows) option.SetActive(false);
            Set(preferences, ("window", window), ("levelText", level), ("speedText", speed), ("energyText", energy), ("fuelText", fuel), ("textSizeText", textSize),
                ("scaleText", scale), ("outlineCheck", displayChecks[0]), ("thicknessText", thickness), ("opacityText", opacity));
            SetArray(preferences, "levelOptions", levels);
            SetArray(preferences, "speedOptions", speeds);
            SetArray(preferences, "energyOptions", energies);
            SetArray(preferences, "fuelOptions", fuels);
            SetArray(preferences, "checks", checks);
            SetArray(preferences, "levelChecks", levelChecks);
            foreach (GameObject option in levels) option.SetActive(false);
            foreach (GameObject option in speeds) option.SetActive(false);
            foreach (GameObject option in energies) option.SetActive(false);
            foreach (GameObject option in fuels) option.SetActive(false);
            window.SetActive(false);
        }

        /// <summary>Same View for Everyone, first, with what it means now under it. Returns the rows.</summary>
        public static List<GameObject> BuildTableView(RectTransform list, TV_Preferences preferences)
        {
            UdonBehaviour udon = Udon(preferences);
            var checks = new List<GameObject>();
            GameObject row = CheckRow(list, "Same View", "Same View for Everyone", 0f, udon, "_ToggleTableView", checks);
            GameObject about = Make("Same View Text", list, typeof(RectTransform), typeof(LayoutElement));
            about.GetComponent<LayoutElement>().preferredHeight = 56f;
            TextMeshProUGUI text = MakeText(about.transform, "Text", "", 16f, 0f, 680f, 56f, 18f);
            text.enableWordWrapping = true;
            text.color = new Color(1f, 1f, 1f, 0.7f);
            text.raycastTarget = false;
            Set(preferences, ("tableViewCheck", checks[0]), ("tableViewText", text));
            return new List<GameObject> { row, about };
        }

        /// <summary>How labels look, over the declutter level, which changes everything under it.</summary>
        public static List<GameObject> BuildLabelLooks(RectTransform list, TV_Preferences preferences)
        {
            UdonBehaviour udon = Udon(preferences);
            var checks = new List<GameObject>();
            TextMeshProUGUI labels = StepRow(list, "Label Opacity", udon, "_LabelsFainter", "_LabelsStronger");
            TextMeshProUGUI text = StepRow(list, "Label Text Opacity", udon, "_TextFainter", "_TextStronger");
            var rows = new List<GameObject>
            {
                labels.transform.parent.gameObject, text.transform.parent.gameObject,
                CheckRow(list, "Text Matches", "Text in the Outline's Color", 0f, udon, "_ToggleTextMatches", checks),
                CheckRow(list, "Labels Right", "Labels at the Top Right, Like Tacview", 0f, udon, "_ToggleLabelsRight", checks),
                CheckRow(list, "Text Left", "Label Text on the Left", 0f, udon, "_ToggleTextLeft", checks),
                CheckRow(list, "Label Everything", "Labels on Ground Units and Ships", 0f, udon, "_ToggleLabelEverything", checks),
                CheckRow(list, "Names Outside Focus", "Only Names Outside Focus", 0f, udon, "_ToggleNamesOutsideFocus", checks),
                CheckRow(list, "Merge Labels", "Merge Overlapping Labels", 0f, udon, "_ToggleMergeLabels", checks),
            };
            Set(preferences, ("labelOpacityText", labels), ("textOpacityText", text), ("textMatchesCheck", checks[0]),
                ("labelsRightCheck", checks[1]), ("textLeftCheck", checks[2]), ("labelEverythingCheck", checks[3]), ("namesOutsideFocusCheck", checks[4]),
                ("mergeLabelsCheck", checks[5]));
            return rows;
        }

        /// <summary>Returns its check mark.</summary>
        public static GameObject BuildAltitude(RectTransform list, TV_Preferences preferences)
        {
            var checks = new List<GameObject>();
            CheckRow(list, "ALT", "Altitude (ALT, ft)", 0f, Udon(preferences), "_ToggleAltitude", checks);
            return checks[0];
        }

        /// <summary>Returns its check mark.</summary>
        public static GameObject BuildAdvantage(RectTransform list, TV_Preferences preferences)
        {
            var checks = new List<GameObject>();
            CheckRow(list, "ADV", "Advantage (ADV: offensive, neutral, defensive)", 0f, Udon(preferences), "_ToggleAdvantage", checks);
            return checks[0];
        }

        public static void BuildLineThickness(RectTransform list, TV_Preferences preferences) =>
            Set(preferences, ("lineText", StepRow(list, "Line Thickness", Udon(preferences), "_LinesThinner", "_LinesThicker")));

        public static void BuildTableRows(RectTransform list, TV_Preferences preferences)
        {
            HeadingRow(list, "Table");
            BuildTabletSize(list, preferences);
            BuildSpeedStep(list, preferences);
            BuildFitSlots(list, preferences);
            BuildMapScales(list, preferences);
        }

        /// <summary>The map's size on the table and how much heights are stretched, which are the table's view in live too.</summary>
        public static void BuildMapScales(RectTransform list, TV_Preferences preferences)
        {
            UdonBehaviour udon = Udon(preferences);
            Set(preferences, ("mapScaleText", StepRow(list, "Map Scale", udon, "_MapSmaller", "_MapBigger")),
                ("heightScaleText", StepRow(list, "Height Exaggeration", udon, "_HeightLower", "_HeightHigher")));
        }

        public static void BuildFitSlots(RectTransform list, TV_Preferences preferences)
        {
            var check = new List<GameObject>();
            CheckRow(list, "Fit Slots", "Zoom to Fit", 0f, Udon(preferences), "_ToggleFitSlots", check);
            Set(preferences, ("fitSlotsCheck", check[0]));
        }

        private static readonly string[] _graphValues = { "(KE + PE) / Mass", "IAS", "TAS", "Mach", "Altitude", "Vertical Speed", "AoA", "G", "Turn Rate", "Turn Radius", "KE", "PE", "SE", "Fuel", "HP", "Distance to Bandit", "Advantage" };

        /// <summary>
        /// A Graph button by the recordings' owner, and the window it opens over the whole UI: the chart across it, with a
        /// line per aircraft over the last few seconds, and a dropdown with what it plots and which aircraft. Under the chart
        /// are the focus slots with the advantage between them, and the playback controls, whose buttons are the table's.
        /// </summary>
        public static TV_Graph BuildGraph(Transform canvas, TV_Player player, TV_PlaybackControls controls, float width, float height)
        {
            var graph = Add<TV_Graph>(Make("Graph View", canvas, typeof(RectTransform)));
            Stretch((RectTransform)graph.transform);
            UdonBehaviour udon = Udon(graph);
            UdonBehaviour playback = Udon(controls);
            Button open = MakeButton(canvas, "Graph", 1110f, 16f, 180f, 44f, udon, "_OpenGraph");
            // Beside Preferences, under the windows.
            open.transform.SetSiblingIndex(canvas.Find("Preferences").GetSiblingIndex() + 1);

            // The whole UI, so there's nothing beside it to click. It blocks clicks behind it.
            GameObject window = Make("Graph Window", graph.transform, typeof(RectTransform));
            Place((RectTransform)window.transform, 0f, 0f, width, height);
            Image panel = MakeImage(window.transform, "Graph Panel", 0f, 0f, width, height, new Color(0.14f, 0.15f, 0.17f, 1f));
            float right = width - 20f; // The panel's inside right edge.
            MakeButton(panel.transform, "Close", right - 130f, 14f, 130f, 44f, udon, "_Close").name = "Close Graph"; // The preferences have a Close.
            float valuesX = right - 130f - 10f - 260f;
            MakeButton(panel.transform, "Values and Aircraft", valuesX, 14f, 260f, 44f, udon, "_Menu");
            // How long the plot covers, a step shorter or longer either side of it.
            float longerX = valuesX - 20f - 44f, spanX = longerX - 110f, shorterX = spanX - 44f;
            MakeButton(panel.transform, "-", shorterX, 14f, 44f, 44f, udon, "_Shorter").name = "Shorter Span";
            TextMeshProUGUI span = MakeText(panel.transform, "Span", "20 s", spanX, 14f, 110f, 44f, 24f);
            span.alignment = TextAlignmentOptions.Center;
            OneLine(span);
            MakeButton(panel.transform, "+", longerX, 14f, 44f, 44f, udon, "_Longer").name = "Longer Span";
            TextMeshProUGUI title = MakeText(panel.transform, "Title", "(KE + PE) / Mass (kJ/kg)", 30f, 14f, shorterX - 20f - 30f, 44f, 30f);
            OneLine(title);

            // The plot across the whole panel, on a darker back, with the highest value at its top left, the lowest at its
            // bottom left, 0 where it is, how long ago its left edge is and "Now" under it, and which line is which under those.
            const float plotX = 80f, plotY = 70f, plotHeight = 340f;
            float plotWidth = right - plotX;
            MakeImage(panel.transform, "Chart Back", plotX, plotY, plotWidth, plotHeight, new Color(0.09f, 0.1f, 0.11f, 1f)).raycastTarget = false;
            GameObject plotObject = Make("Chart", panel.transform, typeof(RectTransform), typeof(RawImage));
            Place((RectTransform)plotObject.transform, plotX, plotY, plotWidth, plotHeight);
            var plot = plotObject.GetComponent<RawImage>();
            Material lines = MakeMaterial("TV_Graph", "KatSoftware/JetSim/Tacview/Graph", Color.white);
            lines.shader = Shader.Find("KatSoftware/JetSim/Tacview/Graph"); // It had Sprites/Default before.
            lines.renderQueue = -1;
            plot.material = lines;
            plot.raycastTarget = false;
            TextMeshProUGUI top = MakeText(panel.transform, "Top", "", 0f, plotY - 10f, 74f, 30f, 18f);
            top.alignment = TextAlignmentOptions.Right;
            TextMeshProUGUI bottom = MakeText(panel.transform, "Bottom", "", 0f, plotY + plotHeight - 20f, 74f, 30f, 18f);
            bottom.alignment = TextAlignmentOptions.Right;
            // Left of the plot, at a height TV_Graph sets by its anchors.
            TextMeshProUGUI zero = MakeText(plotObject.transform, "Zero", "0", 0f, 0f, 74f, 30f, 18f);
            zero.rectTransform.pivot = new Vector2(1f, 0.5f);
            zero.rectTransform.anchorMin = zero.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            zero.rectTransform.anchoredPosition = new Vector2(-6f, 0f);
            zero.alignment = TextAlignmentOptions.Right;
            zero.gameObject.SetActive(false);
            TextMeshProUGUI start = MakeText(panel.transform, "Start", "", plotX, plotY + plotHeight + 4f, 200f, 26f, 18f);
            TextMeshProUGUI end = MakeText(panel.transform, "End", "", right - 200f, plotY + plotHeight + 4f, 200f, 26f, 18f);
            end.alignment = TextAlignmentOptions.Right;
            TextMeshProUGUI legend = MakeText(panel.transform, "Legend", "", plotX, plotY + plotHeight + 30f, plotWidth, 34f, 22f);
            legend.alignment = TextAlignmentOptions.Center;
            OneLine(legend);

            // The slots either side of a bar with the advantage between them: slot 1 offensive at its left end, slot 2 at its right.
            const float slotsY = 484f, slotWidth = 150f;
            Button slot0 = SlotButton(panel.transform, "Slot 1", "None", 20f, playback, "_OpenSlot0", slotsY, slotWidth);
            Button slot1 = SlotButton(panel.transform, "Slot 2", "None", right - slotWidth, playback, "_OpenSlot1", slotsY, slotWidth);
            float barX = 20f + slotWidth + 20f, barWidth = right - slotWidth - 20f - barX;
            Image bar = MakeImage(panel.transform, "Advantage Bar", barX, slotsY + 2f, barWidth, 22f, new Color(0.09f, 0.1f, 0.11f, 1f));
            bar.raycastTarget = false;
            Image left = Anchored(bar.transform, "Slot 1 Half", 0f, 0.5f, Color.gray);
            Image rightHalf = Anchored(bar.transform, "Slot 2 Half", 0.5f, 1f, Color.gray);
            Image fill = Anchored(bar.transform, "Fill", 0.5f, 0.5f, Color.clear);
            Image middle = Anchored(bar.transform, "Neutral", 0.5f, 0.5f, new Color(1f, 1f, 1f, 0.5f));
            middle.rectTransform.sizeDelta = new Vector2(2f, 0f);
            Image marker = Anchored(bar.transform, "Marker", 0.5f, 0.5f, Color.white);
            marker.rectTransform.sizeDelta = new Vector2(4f, 8f); // A little past the bar, above and below.
            TextMeshProUGUI advantage = MakeText(panel.transform, "Advantage", "", barX, slotsY + 26f, barWidth, 28f, 20f);
            advantage.alignment = TextAlignmentOptions.Center;
            OneLine(advantage);

            // The playback controls: the time, a timeline and the table's buttons, which go to TV_PlaybackControls.
            const float timeY = 550f, buttonsY = 600f;
            TextMeshProUGUI time = MakeText(panel.transform, "Graph Time", "0:00 / 0:00", 20f, timeY, 270f, 40f, 24f);
            OneLine(time);
            Slider timeline = MakeSlider(panel.transform, "Graph Timeline", 300f, timeY + 5f, right - 300f, 30f, udon, "_OnTimeline", true);
            _locked.Add(timeline);
            string[] names = { "Restart", "-10", "Play / Pause", "+10", "Slower", "Faster", "Previous Kill", "Next Kill" };
            string[] events = { "_Restart", "_Back10", "_TogglePlay", "_Forward10", "_Slower", "_Faster", "_PreviousKill", "_NextKill" };
            float gap = 12f, buttonWidth = (right - 20f - gap * (names.Length - 1)) / names.Length;
            for (int i = 0; i < names.Length; i++) _locked.Add(MakeButton(panel.transform, names[i], 20f + i * (buttonWidth + gap), buttonsY, buttonWidth, 56f, playback, events[i]));

            // What it plots, and which aircraft: a dropdown under its button, over the plot, which a click beside closes.
            Vector2 panelSize = panel.rectTransform.sizeDelta;
            GameObject menu = Make("Graph Menu", panel.transform, typeof(RectTransform));
            Place((RectTransform)menu.transform, 0f, 0f, panelSize.x, panelSize.y);
            MakeOutside(menu.transform, panelSize.x, panelSize.y, udon, "_Menu");
            const float menuWidth = 720f; // As wide as the preferences', for the checks beside the scroll bar.
            RectTransform list = MakeList(menu.transform, "Graph List", right - menuWidth, 64f, menuWidth, 560f);
            var valueChecks = new List<GameObject>();
            HeadingRow(list, "Value");
            for (int i = 0; i < _graphValues.Length; i++) CheckRow(list, "Value " + i, _graphValues[i], 0f, udon, "_Value" + i, valueChecks);
            HeadingRow(list, "Aircraft");
            TV_ListRow planeRow = ListRowTemplate(list, "Aircraft Template", true);
            Set(planeRow, ("graph", graph));
            menu.SetActive(false);
            window.SetActive(false);
            Set(graph, ("player", player), ("controls", controls), ("window", window), ("plot", plot), ("spanText", span), ("titleText", title), ("topText", top),
                ("bottomText", bottom), ("zeroText", zero), ("startText", start), ("endText", end), ("legendText", legend), ("menu", menu),
                ("timeline", timeline), ("timeText", time), ("slot0Button", slot0), ("slot0Text", slot0.GetComponentInChildren<TextMeshProUGUI>()),
                ("slot1Button", slot1), ("slot1Text", slot1.GetComponentInChildren<TextMeshProUGUI>()), ("advantageLeft", left), ("advantageRight", rightHalf),
                ("advantageFill", fill), ("advantageMarker", marker.rectTransform), ("advantageText", advantage));
            Set(graph, ("planeRowTemplate", planeRow));
            SetArray(graph, "valueChecks", valueChecks);
            udon.enabled = false; // Until it's opened.
            return graph;
        }

        /// <summary>An image from one share of its parent's width to another, as tall as it, that only shows.</summary>
        private static Image Anchored(Transform parent, string name, float from, float to, Color color)
        {
            Image image = MakeImage(parent, name, 0f, 0f, 0f, 0f, color);
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(from, 0f);
            rect.anchorMax = new Vector2(to, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>
        /// The table's label, made the same way, with a TV_SlotLabel that shows the aircraft in a focus slot on it. The world
        /// creator gives it the table's TV_Player. Saved as its own prefab.
        /// </summary>
        public static GameObject BuildSlotLabel()
        {
            GameObject root = new GameObject("Tacview Slot Label");
            GameObject label = MakeLabel(root.transform);
            Transform panel = label.transform.Find("Panel");
            var slotLabel = Add<TV_SlotLabel>(root);
            Set(slotLabel, ("label", label), ("text", label.GetComponentInChildren<TextMeshPro>(true)), ("textPlace", label.transform.Find("Text")), ("panel", panel), ("panelRenderer", panel.GetComponent<Renderer>()));
            return root;
        }

        /// <summary>A focus slot's button, which says what's in it on a second line.</summary>
        private static Button SlotButton(Transform parent, string label, string empty, float x, UdonBehaviour target, string eventName, float y = 476f, float width = 110f)
        {
            Button button = MakeButton(parent, label, x, y, width, 48f, target, eventName);
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.text = label + "\n" + empty;
            text.enableWordWrapping = false;
            text.enableAutoSizing = true;
            text.fontSizeMax = 18f;
            text.fontSizeMin = 11f;
            text.lineSpacing = -12f;
            button.gameObject.AddComponent<CanvasGroup>(); // Greyed out with nothing loaded.
            return button;
        }

        /// <summary>The window that picks what goes in a focus slot, over the controls, with a row for each aircraft and weapon.</summary>
        public static void BuildFocusPicker(Transform canvas, TV_PlaybackControls controls, float width, float height)
        {
            UdonBehaviour udon = Udon(controls);
            GameObject window = Make("Focus Picker", canvas, typeof(RectTransform));
            Place((RectTransform)window.transform, 0f, 0f, width, height);
            MakeOutside(window.transform, width, height, udon, "_ClosePicker");
            Image panel = MakeImage(window.transform, "Focus Picker Panel", 20f, 20f, 740f, 660f, new Color(0.14f, 0.15f, 0.17f, 1f)); // Blocks clicks behind it.
            TextMeshProUGUI title = MakeText(panel.transform, "Title", "Slot 1", 30f, 14f, 400f, 44f, 30f);
            MakeButton(panel.transform, "Close", 600f, 14f, 130f, 44f, udon, "_ClosePicker").name = "Close Picker"; // The preferences have a Close.
            RectTransform list = MakeList(panel.transform, "Focus List", 20f, 72f, 700f, 568f);
            TV_ListRow row = ListRowTemplate(list, "Target Template", false);
            Set(row, ("controls", controls));
            window.SetActive(false);
            Set(controls, ("pickerRoot", window), ("pickerTitle", title), ("pickerRowTemplate", row));
        }

        /// <summary>
        /// The row a list copies for each entry: a TV_ListRow whose button calls its _Click, with a strip in the side's
        /// colour, and a check box in the graph's menu. Its owner is set after.
        /// </summary>
        private static TV_ListRow ListRowTemplate(RectTransform list, string name, bool check)
        {
            const float indent = 14f; // In a menu, as the graph's check rows are.
            GameObject go = Make(name, list, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement), typeof(CanvasGroup));
            go.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
            go.GetComponent<Image>().color = check ? new Color(0.1f, 0.11f, 0.13f, 1f) : new Color(0.16f, 0.18f, 0.2f, 1f);
            TextMeshProUGUI label = check ? MakeText(go.transform, "Label", "", 16f + indent, 3f, 560f - indent, 40f, 22f) : MakeText(go.transform, "Label", "", 24f, 3f, 640f, 40f, 24f);
            OneLine(label);
            Image swatch = MakeImage(go.transform, "Side", 0f, 0f, 10f, _ROW_HEIGHT, Color.white);
            swatch.raycastTarget = false;
            var row = Add<TV_ListRow>(go);
            Set(row, ("button", go.GetComponent<Button>()), ("label", label), ("swatch", swatch));
            if (check)
            {
                Image box = MakeImage(go.transform, "Box", 636f, 8f, 30f, 30f, new Color(0.08f, 0.09f, 0.1f, 1f));
                box.raycastTarget = false;
                Image mark = MakeImage(box.transform, "Check", 5f, 5f, 20f, 20f, new Color(0.35f, 0.65f, 0.95f, 1f));
                mark.raycastTarget = false;
                Set(row, ("check", mark.gameObject));
            }
            UnityEventTools.AddStringPersistentListener(go.GetComponent<Button>().onClick, Udon(row).SendCustomEvent, "_Click");
            go.SetActive(false);
            return row;
        }

        public static void BuildSpeedStep(RectTransform list, TV_Preferences preferences) =>
            Set(preferences, ("speedStepText", StepRow(list, "Playback Speed Step", Udon(preferences), "_SpeedStepSmaller", "_SpeedStepBigger")));

        public static void BuildTabletSize(RectTransform list, TV_Preferences preferences) =>
            Set(preferences, ("sizeText", StepRow(list, "Tablet Size", Udon(preferences), "_TabletSmaller", "_TabletBigger")));

        /// <summary>A field with the preferences as JSON to copy, and buttons that fill it and read it back.</summary>
        public static void BuildShare(RectTransform list, TV_Preferences preferences)
        {
            UdonBehaviour udon = Udon(preferences);
            HeadingRow(list, "Share Preferences");
            GameObject row = Make("Share", list, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
            row.GetComponent<Image>().color = new Color(0.16f, 0.18f, 0.2f, 1f);
            TMP_InputField field = MakeNameField(row.transform, "Share Field", 8f, 4f, 444f, 38f);
            field.characterLimit = 0;
            field.placeholder.GetComponent<TextMeshProUGUI>().text = "Paste preferences here";
            foreach (TextMeshProUGUI t in field.GetComponentsInChildren<TextMeshProUGUI>(true)) t.fontSize = 18f;
            field.pointSize = 18f;
            MakeButton(row.transform, "Export", 458f, 4f, 102f, 38f, udon, "_ExportPreferences");
            MakeButton(row.transform, "Import", 566f, 4f, 102f, 38f, udon, "_ImportPreferences");
            GameObject statusRow = Make("Share Status", list, typeof(RectTransform), typeof(LayoutElement));
            statusRow.GetComponent<LayoutElement>().preferredHeight = 56f;
            TextMeshProUGUI status = MakeText(statusRow.transform, "Text", "Export puts your preferences and keybinds above as text to copy. Paste some there and Import takes them.", 16f, 2f, 650f, 52f, 18f);
            status.enableWordWrapping = true;
            status.color = new Color(1f, 1f, 1f, 0.7f);
            Set(preferences, ("shareField", field), ("shareText", status));
        }

        /// <summary>The last row, a button that asks before it resets.</summary>
        public static void BuildReset(RectTransform list, TV_Preferences preferences)
        {
            GameObject go = Row(list, "Reset", new Color(0.35f, 0.16f, 0.15f, 1f), Udon(preferences), "_Reset");
            MakeIcon(go.transform, 10f, 5f, 36f, TV_UIIcons._RESTART);
            TextMeshProUGUI label = MakeText(go.transform, "Label", TV_Preferences._RESET_LABEL, 54f, 3f, 600f, 40f, 24f);
            Set(preferences, ("resetText", label));
        }

        private static readonly (string heading, string text)[] _credits =
        {
            ("JetSim - Tacview", "KatSoftware\n<size=20><color=#A8B0B8>MIT License. github.com/kat-software/JetSim-Tacview</color></size>"),
            ("Missile, AGM, bomb and SF-1 models", "SaccFlightAndVehicles by Sacchan-VRC\n<size=20><color=#A8B0B8>MIT License. github.com/Sacchan-VRC/SaccFlightAndVehicles</color></size>"),
            ("Icons", "Lucide by Lucide Icons and Contributors\n<size=20><color=#A8B0B8>ISC License. Some are from Feather by Cole Bemis, MIT License. lucide.dev</color></size>\n"
                + "Tabler Icons by Paweł Kuna\n<size=20><color=#A8B0B8>MIT License. tabler.io/icons</color></size>\n"
                + "Phosphor Icons\n<size=20><color=#A8B0B8>MIT License. phosphoricons.com</color></size>\n"
                + "Material Icons by Google\n<size=20><color=#A8B0B8>Apache License 2.0. fonts.google.com/icons</color></size>\n"
                + "Font Awesome Free by Fonticons, Inc.\n<size=20><color=#A8B0B8>CC BY 4.0, creativecommons.org/licenses/by/4.0. fontawesome.com</color></size>\n"
                + "<size=20><color=#A8B0B8>All were drawn in white at one size and put together in pictures.</color></size>"),
            ("Sounds", "UI Audio by Kenney\n<size=20><color=#A8B0B8>CC0. kenney.nl</color></size>"),
            ("Made with", "VR RefAssist by LiveDimensions\n<size=20><color=#A8B0B8>MIT License. github.com/LiveDimensions/VRRefAssist</color></size>"),
            ("Tacview", "Exports open in Tacview by Raia Software.\n<size=20><color=#A8B0B8>This isn't made or endorsed by them. tacview.net</color></size>"),
        };

        /// <summary>Who made what's in the package, over the preferences until Back.</summary>
        public static void BuildCredits(Transform preferencesPanel, TV_Preferences preferences)
        {
            Vector2 size = ((RectTransform)preferencesPanel).rect.size;
            UdonBehaviour udon = Udon(preferences);
            Image panel = MakeImage(preferencesPanel, "Credits Panel", 0f, 0f, size.x, size.y, new Color(0.14f, 0.15f, 0.17f, 1f)); // Blocks clicks behind it.
            MakeText(panel.transform, "Title", "Credits", 30f, 14f, 400f, 44f, 30f);
            MakeButton(panel.transform, "Back", 600f, 14f, 130f, 44f, udon, "_CreditsBack");
            RectTransform list = MakeList(panel.transform, "Credits List", 20f, 72f, 720f, size.y - 92f);
            list.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(12, 12, 4, 12);
            foreach ((string heading, string text) in _credits)
            {
                HeadingRow(list, heading);
                TextMeshProUGUI credit = MakeText(list, heading, text, 0f, 0f, 0f, 0f, 24f);
                credit.enableWordWrapping = true;
                credit.alignment = TextAlignmentOptions.TopLeft;
                credit.margin = new Vector4(8f, 0f, 8f, 0f);
            }
            panel.gameObject.SetActive(false);
            Set(preferences, ("credits", panel.gameObject));
        }

        /// <summary>The shade around a window's panel, which blocks clicks behind it and closes the window.</summary>
        /// <remarks>Beside the panel rather than over it, since a click nothing in the panel takes goes to its parents.</remarks>
        private static void MakeOutside(Transform window, float width, float height, UdonBehaviour target, string eventName)
        {
            Image shade = MakeImage(window, "Outside", 0f, 0f, width, height, new Color(0f, 0f, 0f, 0.7f));
            var button = shade.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            UnityEventTools.AddStringPersistentListener(button.onClick, target.SendCustomEvent, eventName);
        }

        private const string _SOUNDS = "Packages/software.kat.jetsim.tacview/Runtime/Sounds/TV_UI_";

        /// <summary>
        /// Gives a canvas's buttons sounds and haptics. Those that only block clicks, with no transition, get none, and the
        /// preferences' settings make their sounds from TV_Preferences, which knows whether they went on or off.
        /// </summary>
        public static TV_UIFeedback AddFeedback(GameObject canvas)
        {
            var feedback = canvas.GetComponent<TV_UIFeedback>();
            if (!feedback) feedback = Add<TV_UIFeedback>(canvas);
            Set(feedback, ("hoverSource", FeedbackSource(canvas.transform, "Hover Sound")), ("clickSource", FeedbackSource(canvas.transform, "Click Sound")),
                ("hoverClip", Sound("Hover")), ("clickClip", Sound("Click")), ("backClip", Sound("Back")), ("openClip", Sound("Open")),
                ("onClip", Sound("On")), ("offClip", Sound("Off")), ("stepClip", Sound("Step")));

            UdonBehaviour udon = Udon(feedback);
            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (button.transition == Selectable.Transition.None || button.onClick.GetPersistentEventCount() != 1) continue;
                var target = button.onClick.GetPersistentTarget(0);
                string eventName = new SerializedObject(button).FindProperty("m_OnClick.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue;
                bool isPreference = target is UdonBehaviour behaviour && behaviour.GetComponent<TV_Preferences>();
                string sound = ClickSound(eventName, isPreference);
                if (sound != null) UnityEventTools.AddStringPersistentListener(button.onClick, udon.SendCustomEvent, sound);
            }
            return feedback;
        }

        private static string ClickSound(string eventName, bool isPreference)
        {
            switch (eventName)
            {
                case "_Close":
                case "_ClosePicker":
                case "_SaveAsCancel":
                case "_ModalCancel":
                case "_CancelRecord":
                case "_CreditsBack":
                case "_KeybindsBack":
                case "_RebindCancel":
                    return "_Back";
                case "_Open":
                case "_OpenGraph":
                case "_Menu":
                case "_OpenSlot0":
                case "_OpenSlot1":
                case "_SaveAs":
                case "_LevelMenu":
                case "_SpeedMenu":
                case "_EnergyMenu":
                case "_FuelMenu":
                case "_IconsMenu":
                case "_Credits":
                case "_Keybinds":
                case "_SortMenu":
                    return "_Open";
                case "_Record":
                case "_ConfirmRecord":
                    return "_On";
                case "_Stop":
                    return "_Off";
            }
            if (eventName.StartsWith("_Bind") || eventName.StartsWith("_Unbind") || eventName == "_Rebind") return null; // TV_Keybinds makes theirs.
            return isPreference && !eventName.StartsWith("_Level") && !eventName.StartsWith("_Icons") && eventName != "_Reset" ? null : "_Click";
        }

        private static AudioClip Sound(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>(_SOUNDS + name + ".wav");

        /// <summary>Only its own player hears it, as loud wherever they stand.</summary>
        private static AudioSource FeedbackSource(Transform canvas, string name)
        {
            Transform old = canvas.Find(name);
            GameObject go = old ? old.gameObject : Make(name, canvas, typeof(AudioSource), typeof(VRCSpatialAudioSource));
            go.layer = _UI_LAYER;
            var source = go.GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            var spatial = go.GetComponent<VRCSpatialAudioSource>();
            spatial.EnableSpatialization = false;
            spatial.Gain = 0f;
            return source;
        }

        private const string _ICONS = "Packages/software.kat.jetsim.tacview/Prefabs/Icons/TV_Icons_";
        private static readonly string[] _packNames = { "Lucide", "Tabler", "Phosphor", "Material", "Font Awesome" };

        private static void SetNames(TV_Preferences preferences)
        {
            var serialized = new SerializedObject(preferences);
            SerializedProperty names = serialized.FindProperty("iconNames");
            names.arraySize = _packNames.Length;
            for (int i = 0; i < _packNames.Length; i++) names.GetArrayElementAtIndex(i).stringValue = _packNames[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(preferences);
        }

        /// <summary>Puts icons on a canvas's buttons, by what they do, and on the arrows of its menus.</summary>
        public static TV_UIIcons AddIcons(GameObject canvas)
        {
            var icons = canvas.GetComponent<TV_UIIcons>();
            if (!icons) icons = Add<TV_UIIcons>(canvas);
            var packs = new List<Texture>();
            foreach (string name in _packNames) packs.Add(AssetDatabase.LoadAssetAtPath<Texture>(_ICONS + name.Replace(" ", "") + ".png"));

            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (button.transition == Selectable.Transition.None || button.onClick.GetPersistentEventCount() == 0) continue;
                PutIcon(button, EventOf(button));
            }
            // Only the icons: the graph's plot is a RawImage too.
            var images = new List<RawImage>();
            foreach (RawImage image in canvas.GetComponentsInChildren<RawImage>(true))
                if (!IsGraphPlot(image)) images.Add(image);
            foreach (RawImage image in images) image.texture = packs[0];
            SetArray(icons, "images", images);
            SetArray(icons, "packs", packs);
            return icons;
        }

        private static bool IsGraphPlot(Graphic graphic) => graphic.material && graphic.material.shader.name == "KatSoftware/JetSim/Tacview/Graph";

        private static string EventOf(Button button) =>
            new SerializedObject(button).FindProperty("m_OnClick.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue;

        private static void PutIcon(Button button, string eventName)
        {
            if (button.name == "Less") IconOnly(button, TV_UIIcons._LESS);
            else if (button.name == "More") IconOnly(button, TV_UIIcons._MORE);
            else
                switch (eventName)
                {
                    case "_Restart": IconOnly(button, TV_UIIcons._RESTART); break;
                    case "_TogglePlay": IconOnly(button, TV_UIIcons._PLAY); break;
                    case "_Slower": IconOnly(button, TV_UIIcons._SLOWER); break;
                    case "_Faster": IconOnly(button, TV_UIIcons._FASTER); break;
                    case "_PreviousKill": IconBeside(button, TV_UIIcons._PREVIOUS, "Kill"); break;
                    case "_NextKill": IconBeside(button, TV_UIIcons._NEXT, "Kill", right: true); break;
                    case "_ToggleShown": IconBeside(button, TV_UIIcons._SHOW, "Show", widest: "Show"); break;
                    case "_ToggleLock": IconBeside(button, TV_UIIcons._LOCK, "Lock", widest: "Unlock"); break;
                    case "_ToggleLive": IconBeside(button, TV_UIIcons._RECORD, widest: "Stop Live"); break;
                    case "_TogglePreview": IconBeside(button, TV_UIIcons._PREVIEW); break;
                    case "_PlayForEveryone": IconBeside(button, TV_UIIcons._EVERYONE); break;
                    case "_ExportToLog":
                    case "_Export":
                    case "_ExportPreferences": IconBeside(button, TV_UIIcons._EXPORT); break;
                    case "_ImportPreferences": IconBeside(button, TV_UIIcons._DOWNLOAD); break;
                    case "_Menu": IconBeside(button, TV_UIIcons._DOWN, right: true); break;
                    case "_ToggleFollowHeight": IconBeside(button, TV_UIIcons._HEIGHT, widest: "Following Height"); break;
                    case "_Open": IconBeside(button, TV_UIIcons._PREFERENCES); break;
                    case "_PreviousOwner": IconBeside(button, TV_UIIcons._LEFT, "Player"); break;
                    case "_NextOwner": IconBeside(button, TV_UIIcons._RIGHT, "Player", right: true); break;
                    case "_Save":
                    case "_SaveAsConfirm": IconBeside(button, TV_UIIcons._SAVE); break;
                    case "_SaveAs": IconBeside(button, TV_UIIcons._SAVE_AS); break;
                    case "_Load": IconBeside(button, TV_UIIcons._LOAD); break;
                    case "_Delete": IconBeside(button, TV_UIIcons._DELETE); break;
                    case "_Copy": IconBeside(button, TV_UIIcons._COPY); break;
                    case "_LoadFromField": IconBeside(button, TV_UIIcons._DOWNLOAD); break;
                    case "_Record":
                    case "_ConfirmRecord": IconBeside(button, TV_UIIcons._RECORD); break;
                    case "_Stop": IconBeside(button, TV_UIIcons._STOP); break;
                    case "_Close":
                    case "_ClosePicker":
                    case "_CancelRecord":
                    case "_SaveAsCancel":
                    case "_ModalCancel": IconBeside(button, TV_UIIcons._CLOSE); break;
                    case "_Credits": IconBeside(button, TV_UIIcons._CREDITS); break;
                    case "_CreditsBack":
                    case "_KeybindsBack": IconBeside(button, TV_UIIcons._LEFT); break;
                    case "_RebindCancel": IconBeside(button, TV_UIIcons._CLOSE); break;
                    case "_Rebind": IconBeside(button, TV_UIIcons._CONFIRM); break;
                    case "_ModalConfirm": IconBeside(button, TV_UIIcons._CONFIRM, widest: "Replace"); break;
                    default:
                        Transform arrow = button.transform.Find("Box/Arrow");
                        if (!arrow || arrow.GetComponent<RawImage>()) break;
                        Object.DestroyImmediate(arrow.gameObject);
                        MakeIcon(button.transform.Find("Box"), 278f, 2f, 32f, TV_UIIcons._DOWN).name = "Arrow";
                        break;
                }
        }

        private static void IconOnly(Button button, int icon)
        {
            if (button.transform.Find("Icon")) return;
            Vector2 size = ((RectTransform)button.transform).rect.size;
            float side = Mathf.Min(44f, size.y - 4f);
            MakeIcon(button.transform, (size.x - side) / 2f, (size.y - side) / 2f, side, icon);
            Object.DestroyImmediate(button.transform.Find("Text").gameObject);
        }

        /// <summary>An icon to the left or right of the text, with both in the middle of the button. Room is left for the widest text it can have.</summary>
        private static void IconBeside(Button button, int icon, string label = null, bool right = false, string widest = null)
        {
            if (button.transform.Find("Icon")) return;
            const float margin = 4f;
            const float gap = 2f;
            Vector2 size = ((RectTransform)button.transform).rect.size;
            float side = Mathf.Min(36f, size.y - 8f);
            var text = button.transform.Find("Text").GetComponent<TextMeshProUGUI>();
            if (label != null) text.text = label;
            float room = size.x - side - gap - 2f * margin;
            text.enableWordWrapping = true;
            float width = Mathf.Min(room, text.GetPreferredValues(widest ?? text.text, room, size.y).x + 4f);
            text.enableAutoSizing = true;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = 12f;
            float left = (size.x - side - gap - width) / 2f;
            MakeIcon(button.transform, right ? left + width + gap : left, (size.y - side) / 2f, side, icon);
            Place(text.rectTransform, right ? left : left + side + gap, 0f, width, size.y);
            text.alignment = TextAlignmentOptions.Center;
        }

        private static RawImage MakeIcon(Transform parent, float x, float y, float side, int icon)
        {
            GameObject go = Make("Icon", parent, typeof(RectTransform), typeof(RawImage));
            go.layer = parent.gameObject.layer;
            Place((RectTransform)go.transform, x, y, side, side);
            var image = go.GetComponent<RawImage>();
            image.material = AssetDatabase.LoadAssetAtPath<Material>(_UI_MATERIAL);
            image.uvRect = TV_Utils.IconRect(icon);
            image.raycastTarget = false;
            return image;
        }

        /// <summary>Lets TV_Utils.SetInteractable dim the text and icons of the buttons that can be disabled.</summary>
        public static void AddDimming(GameObject canvas)
        {
            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
                if ((button.transform.Find("Icon") || button.name == "-10" || button.name == "+10") && button.name != "Less" && button.name != "More" && !button.GetComponent<CanvasGroup>())
                    button.gameObject.AddComponent<CanvasGroup>();
        }

        /// <summary>The icons that change with what a click does.</summary>
        private static void ShowWithIcons(TV_PlaybackControls controls, GameObject canvas)
        {
            foreach (Button button in canvas.GetComponentsInChildren<Button>(true))
            {
                if (button.onClick.GetPersistentEventCount() == 0 || button.transform.Find("Icon") == null) continue;
                string eventName = EventOf(button);
                var icon = button.transform.Find("Icon").GetComponent<RawImage>();
                var graph = button.GetComponentInParent<TV_Graph>(true);
                if (eventName == "_TogglePlay" && graph) Set(graph, ("playIcon", icon));
                else if (eventName == "_TogglePlay") Set(controls, ("playIcon", icon));
                else if (eventName == "_ToggleShown") Set(controls, ("shownIcon", icon), ("shownText", button.GetComponentInChildren<TextMeshProUGUI>(true)));
                else if (eventName == "_ToggleLock") Set(controls, ("lockIcon", icon), ("lockText", button.GetComponentInChildren<TextMeshProUGUI>(true)));
            }
        }

        private static GameObject Row(RectTransform list, string name, Color color, UdonBehaviour target, string eventName)
        {
            GameObject go = Make(name, list, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
            go.GetComponent<Image>().color = color;
            UnityEventTools.AddStringPersistentListener(go.GetComponent<Button>().onClick, target.SendCustomEvent, eventName);
            return go;
        }

        /// <summary>Opens the rows after it, like a dropdown. Returns the text that says what's chosen.</summary>
        private static TextMeshProUGUI MenuRow(RectTransform list, string name, string label, UdonBehaviour target, string eventName)
        {
            GameObject go = Row(list, name, new Color(0.16f, 0.18f, 0.2f, 1f), target, eventName);
            MakeText(go.transform, "Label", label, 16f, 3f, 320f, 40f, 24f);
            Image box = MakeImage(go.transform, "Box", 350f, 5f, 316f, 36f, new Color(0.08f, 0.09f, 0.1f, 1f));
            box.raycastTarget = false;
            TextMeshProUGUI chosen = MakeText(box.transform, "Chosen", "", 12f, 0f, 260f, 36f, 22f);
            MakeText(box.transform, "Arrow", "v", 284f, 0f, 24f, 34f, 22f);
            return chosen;
        }

        /// <summary>What the rows after it are about.</summary>
        private static void HeadingRow(RectTransform list, string label)
        {
            GameObject go = Make(label + " Heading", list, typeof(RectTransform), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
            TextMeshProUGUI text = MakeText(go.transform, "Label", label, 8f, 6f, 600f, 40f, 26f);
            text.color = new Color(0.55f, 0.78f, 1f, 1f);
            text.fontStyle = FontStyles.Bold;
        }

        /// <summary>A setting with a button to each side of its value. Returns the value's text.</summary>
        private static TextMeshProUGUI StepRow(RectTransform list, string name, UdonBehaviour target, string lessEvent, string moreEvent)
        {
            GameObject go = Make(name, list, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().preferredHeight = _ROW_HEIGHT;
            go.GetComponent<Image>().color = new Color(0.16f, 0.18f, 0.2f, 1f);
            MakeText(go.transform, "Label", name, 16f, 3f, 420f, 40f, 24f);
            MakeStep(go.transform, "Less", "-", 452f, target, lessEvent);
            TextMeshProUGUI value = MakeText(go.transform, "Value", "", 512f, 3f, 94f, 40f, 24f);
            value.alignment = TextAlignmentOptions.Center;
            MakeStep(go.transform, "More", "+", 610f, target, moreEvent);
            return value;
        }

        private static void MakeStep(Transform row, string name, string sign, float x, UdonBehaviour target, string eventName)
        {
            Button button = MakeButton(row, sign, x, 4f, 56f, 38f, target, eventName);
            button.name = name;
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = 30f;
        }

        /// <summary>A setting with a check box, indented when it's in a menu.</summary>
        private static GameObject CheckRow(RectTransform list, string name, string label, float indent, UdonBehaviour target, string eventName, List<GameObject> checks)
        {
            bool inMenu = indent > 0f;
            GameObject go = Row(list, name, inMenu ? new Color(0.1f, 0.11f, 0.13f, 1f) : new Color(0.16f, 0.18f, 0.2f, 1f), target, eventName);
            MakeText(go.transform, "Label", label, 16f + indent, 3f, 560f - indent, 40f, inMenu ? 22f : 24f);
            Image box = MakeImage(go.transform, "Box", 636f, 8f, 30f, 30f, new Color(0.08f, 0.09f, 0.1f, 1f));
            box.raycastTarget = false;
            Image check = MakeImage(box.transform, "Check", 5f, 5f, 20f, 20f, new Color(0.35f, 0.65f, 0.95f, 1f));
            check.raycastTarget = false;
            checks.Add(check.gameObject);
            return go;
        }

        public const float _PANEL_WIDTH = 740f;
        public const float _PANEL_HEIGHT = 150f;

        /// <summary>Starts, stops, saves and exports recordings, with how long it's been going. Its warning covers it while it asks.</summary>
        public static TV_RecordingPanel BuildRecordingPanel(GameObject go, float x, float y)
        {
            Place((RectTransform)go.transform, x, y, _PANEL_WIDTH, _PANEL_HEIGHT);
            var panel = Add<TV_RecordingPanel>(go);
            UdonBehaviour udon = Udon(panel);
            Transform p = go.transform;
            MakeImage(p, "Background", 0f, 0f, _PANEL_WIDTH, _PANEL_HEIGHT, new Color(0.11f, 0.12f, 0.14f, 1f)).raycastTarget = false;
            Image light = MakeImage(p, "Recording Light", 16f, 18f, 22f, 22f, new Color(0.95f, 0.2f, 0.15f, 1f));
            light.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
            light.raycastTarget = false;
            TextMeshProUGUI state = MakeText(p, "State", "Ready to record", 48f, 8f, 360f, 42f, 28f);
            OneLine(state);
            TextMeshProUGUI time = MakeText(p, "Time", "0:00 / 30:00", 410f, 8f, 316f, 42f, 34f);
            time.alignment = TextAlignmentOptions.Right;
            Slider bar = MakeSlider(p, "Time Bar", 14f, 56f, _PANEL_WIDTH - 28f, 14f, null, null, false);
            bar.fillRect.GetComponent<Image>().color = new Color(0.95f, 0.2f, 0.15f, 1f);
            TextMeshProUGUI last = MakeText(p, "Last Recording", "", 16f, 78f, 240f, 64f, 22f);
            last.enableWordWrapping = true;
            last.enableAutoSizing = true; // Why it couldn't be saved can be long.
            last.fontSizeMin = 14f;
            last.fontSizeMax = 22f;
            Button record = MakeButton(p, "Record", 272f, 82f, 106f, 56f, udon, "_Record");
            record.GetComponent<Image>().color = new Color(0.55f, 0.16f, 0.14f, 1f);
            Button stop = MakeButton(p, "Stop", 388f, 82f, 106f, 56f, udon, "_Stop");
            Button save = MakeButton(p, "Save", 504f, 82f, 106f, 56f, udon, "_Save");
            save.name = "Save Recording"; // The saved recordings have a Save too.
            save.GetComponent<Image>().color = new Color(0.22f, 0.42f, 0.62f, 1f);
            Button export = MakeButton(p, "Export", 620f, 82f, 106f, 56f, udon, "_Export");
            export.name = "Export Recording"; // The table has an Export to Log too.

            Image warning = MakeImage(p, "Warning", 0f, 0f, _PANEL_WIDTH, _PANEL_HEIGHT, new Color(0.2f, 0.12f, 0.06f, 1f)); // Blocks clicks behind it.
            TextMeshProUGUI warningText = MakeText(warning.transform, "Warning Text", "", 16f, 6f, _PANEL_WIDTH - 32f, 72f, 24f);
            warningText.alignment = TextAlignmentOptions.Center;
            warningText.enableWordWrapping = true;
            MakeButton(warning.transform, "Cancel", 150f, 82f, 210f, 56f, udon, "_CancelRecord");
            Button replace = MakeButton(warning.transform, "Record Anyway", 380f, 82f, 210f, 56f, udon, "_ConfirmRecord");
            replace.GetComponent<Image>().color = new Color(0.55f, 0.2f, 0.18f, 1f);
            warning.gameObject.SetActive(false);

            Set(panel, ("recordButton", record), ("stopButton", stop), ("saveButton", save), ("exportButton", export), ("stateText", state), ("timeText", time), ("timeBar", bar), ("recordingLight", light.gameObject),
                ("lastText", last), ("warningRoot", warning.gameObject), ("warningText", warningText));
            return panel;
        }

        /// <summary>A text that gets smaller instead of going on to another line.</summary>
        public static void OneLine(TextMeshProUGUI text)
        {
            text.enableWordWrapping = false;
            text.enableAutoSizing = true;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = 14f;
        }

        /// <summary>Covers part of a bar that isn't kept. Starts with no width.</summary>
        private static RectTransform Shade(RectTransform parent, string name)
        {
            Image image = MakeImage(parent, name, 0f, 0f, 0f, 0f, new Color(0f, 0f, 0f, 0.65f));
            image.raycastTarget = false;
            bool before = name == "Cut Before";
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(before ? 0f : 1f, 0f);
            rect.anchorMax = new Vector2(before ? 0f : 1f, 1f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        /// <summary>A slider that's only a handle, over the whole track, with the handle's middle on its time.</summary>
        private static Slider TrimSlider(Transform bar, string name, UdonBehaviour target, bool start)
        {
            GameObject go = Make(name, bar, typeof(RectTransform), typeof(Slider));
            Stretch((RectTransform)go.transform);
            var area = (RectTransform)Make("Handle Slide Area", go.transform, typeof(RectTransform)).transform;
            Stretch(area);
            Image handle = MakeImage(area, "Handle", 0f, 0f, 0f, 0f, new Color(1f, 0.82f, 0.35f, 1f));
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);
            handle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            handle.rectTransform.sizeDelta = new Vector2(_HANDLE_WIDTH, 6f);
            handle.rectTransform.anchoredPosition = Vector2.zero;
            MakeText(handle.transform, "Grip", start ? "[" : "]", 0f, 0f, _HANDLE_WIDTH, 34f, 26f).color = Color.black;
            var grip = handle.GetComponentInChildren<TextMeshProUGUI>();
            Stretch(grip.rectTransform);
            grip.alignment = TextAlignmentOptions.Center;

            var slider = go.GetComponent<Slider>();
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.SetValueWithoutNotify(start ? 0f : 1f);
            UnityEventTools.AddStringPersistentListener(slider.onValueChanged, target.SendCustomEvent, "_OnTrimChanged");
            return slider;
        }

        /// <summary>A scroll view with a vertical scrollbar. Returns its content, which grows with its rows.</summary>
        private static RectTransform MakeList(Transform parent, string name, float x, float y, float width, float height)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(ScrollRect));
            Place((RectTransform)go.transform, x, y, width, height);
            MakeImage(go.transform, "Background", 0f, 0f, width, height, new Color(0.11f, 0.12f, 0.14f, 1f)).raycastTarget = false;

            const float bar = 18f;
            GameObject viewport = Make("Viewport", go.transform, typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            var viewportRect = (RectTransform)viewport.transform;
            Stretch(viewportRect);
            viewportRect.offsetMax = new Vector2(-bar, 0f);
            viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f); // Catches drags between rows.

            GameObject content = Make("Content", viewport.transform, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var contentRect = (RectTransform)content.transform;
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;
            var layout = content.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 4f;
            layout.padding = new RectOffset(4, 4, 4, 4);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject scrollbar = Make("Scrollbar", go.transform, typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            var scrollbarRect = (RectTransform)scrollbar.transform;
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.sizeDelta = new Vector2(bar, 0f);
            scrollbarRect.anchoredPosition = Vector2.zero;
            scrollbar.GetComponent<Image>().color = new Color(0.18f, 0.2f, 0.22f, 1f);
            var slidingArea = (RectTransform)Make("Sliding Area", scrollbar.transform, typeof(RectTransform)).transform;
            Stretch(slidingArea);
            Image handle = MakeImage(slidingArea, "Handle", 0f, 0f, 0f, 0f, new Color(0.6f, 0.64f, 0.68f, 1f));
            Stretch(handle.rectTransform);
            var bars = scrollbar.GetComponent<Scrollbar>();
            bars.handleRect = handle.rectTransform;
            bars.targetGraphic = handle;
            bars.direction = Scrollbar.Direction.BottomToTop;

            var scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.verticalScrollbar = bars;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scroll.scrollSensitivity = 0f;
            return contentRect;
        }

        /// <summary>The row TV_SavedRecordings copies for each recording: a button that selects it, with two lines of text.</summary>
        private static TV_SavedRecordingRow MakeRow(RectTransform content, TV_SavedRecordings saved)
        {
            GameObject go = Make("Row Template", content, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().preferredHeight = 52f;
            var background = go.GetComponent<Image>();
            background.color = new Color(0.16f, 0.18f, 0.2f, 1f);
            TextMeshProUGUI label = MakeText(go.transform, "Label", "", 0f, 0f, 0f, 0f, 18f);
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(10f, 2f);
            label.rectTransform.offsetMax = new Vector2(-84f, -2f);
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            TextMeshProUGUI size = MakeText(go.transform, "Size", "", 0f, 0f, 0f, 0f, 18f);
            size.rectTransform.anchorMin = new Vector2(1f, 0f);
            size.rectTransform.anchorMax = new Vector2(1f, 1f);
            size.rectTransform.pivot = new Vector2(1f, 0.5f);
            size.rectTransform.sizeDelta = new Vector2(76f, 0f);
            size.rectTransform.anchoredPosition = new Vector2(-8f, 0f);
            size.alignment = TextAlignmentOptions.Right;
            var row = Add<TV_SavedRecordingRow>(go);
            Set(row, ("savedRecordings_Singleton", saved), ("label", label), ("sizeLabel", size), ("background", background));
            UnityEventTools.AddStringPersistentListener(go.GetComponent<Button>().onClick, Udon(row).SendCustomEvent, "_Select");
            go.SetActive(false);
            return row;
        }

        /// <summary>What the list of recordings is sorted by and which way, over its details, with a menu that a click beside it closes.</summary>
        public static void BuildSorting(Transform parent, TV_SavedRecordings saved, float width, float height)
        {
            UdonBehaviour saving = Udon(saved);
            Button sort = MakeButton(parent, "Sort", 1200f, 64f, 136f, 44f, saving, "_SortMenu");
            Button direction = MakeButton(parent, "Sort Direction", 1344f, 64f, 136f, 44f, saving, "_SortReverse");
            IconBeside(sort, TV_UIIcons._DOWN, "Date", right: true, widest: "Duration");
            IconBeside(direction, TV_UIIcons._HEIGHT, "Newest", widest: "Smallest");

            GameObject menu = Make("Sort Menu", parent, typeof(RectTransform));
            Place((RectTransform)menu.transform, 0f, 0f, width, height);
            MakeOutside(menu.transform, width, height, saving, "_SortMenuClose");
            Color clear = new Color(0f, 0f, 0f, 0.01f); // A menu doesn't need the rest darkened.
            menu.transform.Find("Outside").GetComponent<Image>().color = clear;
            Image panel = MakeImage(menu.transform, "Sort Panel", 1196f, 112f, 288f, 6f * 48f + 8f, new Color(0.2f, 0.22f, 0.25f, 1f));
            string[] names = { "Date Recorded", "Name", "Size", "Author", "Duration", "Last Saved" };
            string[] events = { "_SortByDate", "_SortByName", "_SortBySize", "_SortByAuthor", "_SortByDuration", "_SortBySaved" };
            var checks = new List<GameObject>();
            for (int i = 0; i < names.Length; i++)
            {
                Button option = MakeButton(panel.transform, names[i], 6f, 6f + i * 48f, 276f, 44f, saving, events[i]);
                option.name = "Sort by " + names[i];
                option.GetComponent<Image>().color = new Color(0.13f, 0.14f, 0.16f, 1f);
                RectTransform text = option.GetComponentInChildren<TextMeshProUGUI>().rectTransform;
                Place(text, 50f, 0f, 220f, 44f);
                text.GetComponent<TextMeshProUGUI>().alignment = TextAlignmentOptions.Left;
                RawImage check = MakeIcon(option.transform, 8f, 5f, 34f, TV_UIIcons._CONFIRM);
                check.name = "Check";
                checks.Add(check.gameObject);
            }
            menu.SetActive(false);
            Set(saved, ("sortText", sort.transform.Find("Text").GetComponent<TextMeshProUGUI>()), ("directionText", direction.transform.Find("Text").GetComponent<TextMeshProUGUI>()),
                ("sortMenu", menu));
            SetArray(saved, "sortChecks", checks);
        }

        /// <summary>A window over the whole UI that asks for a recording's name.</summary>
        private static void MakeSaveAs(Transform parent, TV_SavedRecordings saved, UdonBehaviour saving, float width, float height)
        {
            Image shade = MakeImage(parent, "Save As Window", 0f, 0f, width, height, new Color(0f, 0f, 0f, 0.7f)); // Blocks clicks behind it.
            Image panel = MakeImage(shade.transform, "Save As Panel", (width - 620f) / 2f, (height - 250f) / 2f, 620f, 250f, new Color(0.14f, 0.15f, 0.17f, 1f));
            MakeText(panel.transform, "Title", "Save As", 30f, 20f, 160f, 40f, 28f);
            TextMeshProUGUI source = MakeText(panel.transform, "Source", "", 190f, 22f, 400f, 40f, 20f);
            source.alignment = TextAlignmentOptions.Right;
            TMP_InputField field = MakeNameField(panel.transform, "Name", 30f, 76f, 560f, 56f);
            MakeText(panel.transform, "Limit", "Up to " + TV_SavedRecordings._MAX_NAME + " characters", 30f, 136f, 290f, 28f, 18f).color = new Color(1f, 1f, 1f, 0.55f);
            Button other = MakeButton(panel.transform, "Other Recording", 350f, 136f, 240f, 32f, saving, "_SaveAsOther");
            var otherText = other.GetComponentInChildren<TextMeshProUGUI>();
            otherText.text = "Save the shared one";
            otherText.fontSize = 18f;
            MakeButton(panel.transform, "Cancel", 60f, 180f, 230f, 56f, saving, "_SaveAsCancel");
            Button confirm = MakeButton(panel.transform, "Save", 330f, 180f, 230f, 56f, saving, "_SaveAsConfirm");
            confirm.GetComponent<Image>().color = new Color(0.22f, 0.42f, 0.62f, 1f);
            Set(saved, ("saveAsRoot", shade.gameObject), ("nameField", field), ("saveAsText", source), ("saveAsOther", other.gameObject), ("saveAsOtherText", otherText));
            shade.gameObject.SetActive(false);
        }

        /// <summary>A single-line TextMeshPro input field, limited to the longest name.</summary>
        private static TMP_InputField MakeNameField(Transform parent, string name, float x, float y, float width, float height)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            Place((RectTransform)go.transform, x, y, width, height);
            go.GetComponent<Image>().color = new Color(0.08f, 0.09f, 0.1f, 1f);
            var area = (RectTransform)Make("Text Area", go.transform, typeof(RectTransform), typeof(RectMask2D)).transform;
            Stretch(area);
            area.offsetMin = new Vector2(12f, 6f);
            area.offsetMax = new Vector2(-12f, -6f);
            TextMeshProUGUI placeholder = MakeText(area, "Placeholder", "Name", 0f, 0f, 0f, 0f, 24f);
            Stretch(placeholder.rectTransform);
            placeholder.color = new Color(1f, 1f, 1f, 0.35f);
            TextMeshProUGUI text = MakeText(area, "Text", "", 0f, 0f, 0f, 0f, 24f);
            Stretch(text.rectTransform);
            text.enableWordWrapping = false;
            var field = go.GetComponent<TMP_InputField>();
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.characterLimit = TV_SavedRecordings._MAX_NAME;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.fontAsset = text.font;
            field.pointSize = 24f;
            return field;
        }

        /// <summary>A window over the whole UI that asks before deleting or replacing a recording.</summary>
        private static void MakeModal(Transform parent, TV_SavedRecordings saved, UdonBehaviour saving, float width, float height)
        {
            Image shade = MakeImage(parent, "Confirmation", 0f, 0f, width, height, new Color(0f, 0f, 0f, 0.7f)); // Blocks clicks behind it.
            Image panel = MakeImage(shade.transform, "Window", (width - 620f) / 2f, (height - 240f) / 2f, 620f, 240f, new Color(0.14f, 0.15f, 0.17f, 1f));
            TextMeshProUGUI question = MakeText(panel.transform, "Question", "", 30f, 24f, 560f, 120f, 24f);
            question.alignment = TextAlignmentOptions.Center;
            MakeButton(panel.transform, "Cancel", 60f, 160f, 230f, 56f, saving, "_ModalCancel");
            Button confirm = MakeButton(panel.transform, "Confirm", 330f, 160f, 230f, 56f, saving, "_ModalConfirm");
            confirm.GetComponent<Image>().color = new Color(0.55f, 0.2f, 0.18f, 1f);
            Set(saved, ("modalRoot", shade.gameObject), ("modalText", question), ("modalConfirmText", confirm.GetComponentInChildren<TextMeshProUGUI>()));
            shade.gameObject.SetActive(false);
        }

        private static Button MakeButton(Transform parent, string label, float x, float y, float width, float height, UdonBehaviour target, string eventName)
        {
            GameObject go = Make(label, parent, typeof(RectTransform), typeof(Image), typeof(Button));
            Place((RectTransform)go.transform, x, y, width, height);
            go.GetComponent<Image>().color = new Color(0.22f, 0.25f, 0.28f, 1f);
            var button = go.GetComponent<Button>();
            UnityEventTools.AddStringPersistentListener(button.onClick, target.SendCustomEvent, eventName);
            TextMeshProUGUI text = MakeText(go.transform, "Text", label, 0f, 0f, width, height, 22f);
            text.alignment = TextAlignmentOptions.Center;
            return button;
        }

        private static Slider MakeSlider(Transform parent, string name, float x, float y, float width, float height, UdonBehaviour target, string eventName, bool interactable)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(Slider));
            Place((RectTransform)go.transform, x, y, width, height);
            Image background = MakeImage(go.transform, "Background", 0f, 0f, width, height, new Color(0.18f, 0.2f, 0.22f, 1f));
            Stretch(background.rectTransform);

            // The handle's middle slides between half its width in from each end, so all of it stays on the slider, and the
            // fill ends at its middle. A slider without a handle fills from end to end.
            float inset = interactable ? _HANDLE_WIDTH * 0.5f : 0f;
            var fillArea = (RectTransform)Make("Fill Area", go.transform, typeof(RectTransform)).transform;
            Stretch(fillArea);
            fillArea.offsetMin = new Vector2(inset, 0f);
            fillArea.offsetMax = new Vector2(-inset, 0f);
            Image fill = MakeImage(fillArea, "Fill", 0f, 0f, 0f, 0f, new Color(0.35f, 0.6f, 0.9f, 1f));
            Stretch(fill.rectTransform);
            fill.rectTransform.offsetMin = new Vector2(-inset, 0f); // From the slider's own left end.

            var handleArea = (RectTransform)Make("Handle Slide Area", go.transform, typeof(RectTransform)).transform;
            Stretch(handleArea);
            handleArea.offsetMin = new Vector2(inset, 0f);
            handleArea.offsetMax = new Vector2(-inset, 0f);
            Image handle = MakeImage(handleArea, "Handle", 0f, 0f, 0f, 0f, new Color(0.9f, 0.92f, 0.95f, 1f));
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);
            handle.rectTransform.pivot = new Vector2(0.5f, 0.5f); // Its middle on the value, not its left edge.
            handle.rectTransform.sizeDelta = new Vector2(_HANDLE_WIDTH, 0f);
            handle.rectTransform.anchoredPosition = Vector2.zero;

            var slider = go.GetComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = interactable ? handle.rectTransform : null;
            slider.targetGraphic = handle;
            slider.interactable = interactable;
            handle.gameObject.SetActive(interactable);
            if (target) UnityEventTools.AddStringPersistentListener(slider.onValueChanged, target.SendCustomEvent, eventName);
            return slider;
        }

        private static VRCUrlInputField MakeUrlField(Transform parent, string name, float x, float y, float width, float height, UdonBehaviour target)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(Image), typeof(VRCUrlInputField));
            Place((RectTransform)go.transform, x, y, width, height);
            go.GetComponent<Image>().color = new Color(0.15f, 0.16f, 0.18f, 1f);
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Text placeholder = LegacyText(go.transform, "Placeholder", "Paste a .jstc URL", font, new Color(1f, 1f, 1f, 0.4f));
            Text text = LegacyText(go.transform, "Text", "", font, Color.white);
            var field = go.GetComponent<VRCUrlInputField>();
            field.textComponent = text;
            field.placeholder = placeholder;
            UnityEventTools.AddStringPersistentListener(field.onEndEdit, target.SendCustomEvent, "_LoadFromField");
            return field;
        }

        private static Text LegacyText(Transform parent, string name, string value, Font font, Color color)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            Stretch(rect);
            rect.offsetMin = new Vector2(10f, 4f);
            rect.offsetMax = new Vector2(-10f, -4f);
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = 20;
            text.color = color;
            text.text = value;
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            return text;
        }

        private static TextMeshProUGUI MakeText(Transform parent, string name, string value, float x, float y, float width, float height, float size)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, x, y, width, height);
            var text = go.GetComponent<TextMeshProUGUI>();
            text.text = value;
            text.fontSize = size;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.Left;
            text.raycastTarget = false;
            return text;
        }

        private static Image MakeImage(Transform parent, string name, float x, float y, float width, float height, Color color)
        {
            GameObject go = Make(name, parent, typeof(RectTransform), typeof(Image));
            Place((RectTransform)go.transform, x, y, width, height);
            var image = go.GetComponent<Image>();
            image.color = color;
            return image;
        }

        /// <summary>A thin tick the controls copy for each event of its kind, at its time along the timeline.</summary>
        private static GameObject Mark(RectTransform parent, string name, Color color)
        {
            Image image = MakeImage(parent, name, 0f, 0f, 0f, 0f, color);
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(4f, 0f);
            rect.anchoredPosition = Vector2.zero;
            image.raycastTarget = false;
            image.gameObject.SetActive(false);
            return image.gameObject;
        }

        /// <summary>
        /// Takes graphics off Unity's UI shader, which the SDK's Build Panel warns about, and keeps the UI from reacting to
        /// walking around, which VRWorldToolkit's World Debugger warns about.
        /// </summary>
        /// <remarks>Text in the world is drawn with its font's material whatever this is, but the warning is about it too.</remarks>
        private static void AvoidAlerts(GameObject root)
        {
            var superSampled = AssetDatabase.LoadAssetAtPath<Material>(_UI_MATERIAL);
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (graphic is TextMeshProUGUI) continue;
                if (IsGraphPlot(graphic)) continue; // It draws with its own.
                graphic.material = graphic is TextMeshPro text ? text.fontSharedMaterial : superSampled;
            }
            foreach (Selectable selectable in root.GetComponentsInChildren<Selectable>(true))
                selectable.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        /// <summary>Places a rect by its top-left corner, in pixels from the parent's top-left.</summary>
        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        #endregion // UI

        #region OBJECTS

        private static GameObject Make(string name, Transform parent, params Type[] types)
        {
            var go = new GameObject(name, types);
            if (parent) go.transform.SetParent(parent, false);
            else if (_scene.IsValid()) SceneManager.MoveGameObjectToScene(go, _scene);
            return go;
        }

        private static T Add<T>(GameObject go) where T : UdonSharpBehaviour => go.AddUdonSharpComponent<T>();

        private static UdonBehaviour Udon(UdonSharpBehaviour behaviour) => UdonSharpEditorUtility.GetBackingUdonBehaviour(behaviour);

        private static GameObject Primitive(string name, string mesh, Transform parent, Material material)
        {
            GameObject go = Make(name, parent, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>(mesh);
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>One of the package's models.</summary>
        private static GameObject Model(string name, string file, Transform parent, Material material)
        {
            GameObject go = Make(name, parent, typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(_FOLDER + "Models/" + file);
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private static GameObject Template(GameObject go, Vector3 scale)
        {
            go.transform.localScale = scale;
            go.SetActive(false);
            return go;
        }

        /// <summary>Local space, emitting nothing by itself: the player emits each bullet.</summary>
        private static ParticleSystem Tracers(Transform parent)
        {
            GameObject go = Make("Tracers", parent, typeof(ParticleSystem));
            var system = go.GetComponent<ParticleSystem>();
            system.Stop();
            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.playOnAwake = false;
            main.maxParticles = 5000;
            main.startSize = 0.003f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.85f, 0.2f, 1f);
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            Stretched(go.GetComponent<ParticleSystemRenderer>());
            go.SetActive(false);
            return system;
        }

        /// <summary>Ten times as long as they're wide, like SaccFlight's tracers. Their shader gets each particle's centre and velocity.</summary>
        public static void Stretched(ParticleSystemRenderer renderer)
        {
            Material material = MakeMaterial("TV_Tracer", "KatSoftware/JetSim/Tacview/Tracer", Color.white);
            material.shader = Shader.Find("KatSoftware/JetSim/Tacview/Tracer"); // It had the particles' shader before.
            material.renderQueue = _EFFECT_QUEUE;
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.allowRoll = false;
            renderer.lengthScale = 10f;
            renderer.velocityScale = 0f;
            renderer.cameraVelocityScale = 0f;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
                ParticleSystemVertexStream.Center, ParticleSystemVertexStream.Velocity,
            });
        }

        /// <summary>A panel with six lines of text in front of it, both from the label's place up.</summary>
        public static GameObject MakeLabel(Transform parent)
        {
            const float width = 0.1f;
            const float height = 0.07f;
            GameObject label = Make("Label", parent);
            GameObject panel = Primitive("Panel", "Quad.fbx", label.transform, MakeMaterial("TV_Label", "KatSoftware/JetSim/Tacview/Label", Color.white));
            panel.GetComponent<MeshRenderer>().sharedMaterial.enableInstancing = true;
            panel.transform.localPosition = new Vector3(0f, height / 2f, 0.0005f);
            panel.transform.localScale = new Vector3(width, height, 1f);
            GameObject textObject = Make("Text", label.transform);
            var text = textObject.AddComponent<TextMeshPro>();
            text.fontSize = 0.085f;
            text.color = Color.black;
            // On the baseline, so the lines are where TV_Player puts the bars, whatever glyphs a name has.
            text.alignment = TextAlignmentOptions.Baseline;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.rectTransform.sizeDelta = new Vector2(width, height);
            text.transform.localPosition = new Vector3(0f, height / 2f, 0f);
            text.fontSharedMaterial = TextMaterial(text);
            label.SetActive(false);
            return label;
        }

        public static GameObject MakeLines(Transform parent)
        {
            GameObject go = Make("Lines", parent, typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            Material material = MakeMaterial("TV_Lines", "KatSoftware/JetSim/Tacview/Lines", Color.white);
            material.enableInstancing = true;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        public static GameObject MakeOutline(Transform parent)
        {
            GameObject go = Make("Outline", parent, typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            Material color = MakeMaterial("TV_Outline", "KatSoftware/JetSim/Tacview/Outline", Color.white);
            Material depth = MakeMaterial("TV_OutlineDepth", "KatSoftware/JetSim/Tacview/Outline Depth", Color.white);
            color.enableInstancing = true;
            depth.enableInstancing = true;
            Material behind = MakeMaterial("TV_Behind", "KatSoftware/JetSim/Tacview/Behind", new Color(0.8f, 0.8f, 0.8f, 1f));
            behind.enableInstancing = true;
            renderer.sharedMaterials = new[] { color, depth, behind }; // A part of the mesh each, and the last one again.
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        /// <summary>The player object that recordings are saved in, as its own prefab, since it has to be in the scene by itself.</summary>
        public static GameObject MakePlayerObject()
        {
            GameObject go = Make("Tacview Player Object", null, typeof(VRCPlayerObject), typeof(VRCEnablePersistence));
            Add<TV_RecordingStore>(go);
            return go;
        }

        public static GameObject MakeWeaponTrail(Transform parent)
        {
            GameObject go = Make("Weapon Trails", parent, typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = MakeMaterial("TV_WeaponTrail", "KatSoftware/JetSim/Tacview/Weapon Trail", Color.white);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        public static GameObject MakeRibbon(Transform parent)
        {
            GameObject go = Make("Trails", parent, typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = MakeMaterial("TV_Ribbon", "KatSoftware/JetSim/Tacview/Ribbon", Color.white);
            renderer.sharedMaterial.enableInstancing = true; // TV_Player draws a trail an aircraft, instanced.
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        /// <summary>Local space, emitting nothing by itself, slowed by the air: the player emits each flare or chaff bundle.</summary>
        public static ParticleSystem MakeDecoys(string name, Transform parent, float size, Color color)
        {
            GameObject go = Make(name, parent, typeof(ParticleSystem));
            var system = go.GetComponent<ParticleSystem>();
            system.Stop();
            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.playOnAwake = false;
            main.maxParticles = 500;
            main.startSize = size;
            main.startSpeed = 0f;
            main.startColor = color;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            ParticleSystem.LimitVelocityOverLifetimeModule air = system.limitVelocityOverLifetime;
            air.enabled = true;
            air.limit = 0f;
            air.dampen = 0.0488f; // The player sets it.
            ParticleSystem.ColorOverLifetimeModule fade = system.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            Material material = MakeMaterial("TV_Decoy", "KatSoftware/JetSim/Tacview/Particle", Color.white);
            material.renderQueue = _EFFECT_QUEUE;
            if (!material.mainTexture) material.mainTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.allowRoll = false; // It looks odd in VR.
            go.SetActive(false);
            return system;
        }

        /// <summary>The font's material, drawn after the labels' panels and before any UI. A sorting order would put it over the UI.</summary>
        private static Material TextMaterial(TMP_Text text)
        {
            const string path = _FOLDER + "Materials/TV_Text.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;
            var material = new Material(text.fontSharedMaterial) { shader = Shader.Find("KatSoftware/JetSim/Tacview/Text"), renderQueue = _TEXT_QUEUE };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        /// <summary>A material asset next to the prefab, made once and kept, so a world creator's edits to it stay.</summary>
        private static Material MakeMaterial(string name, string shader, Color color)
        {
            string path = _FOLDER + "Materials/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;
            if (!AssetDatabase.IsValidFolder(_FOLDER + "Materials")) AssetDatabase.CreateFolder(_FOLDER.TrimEnd('/'), "Materials");
            var material = new Material(Shader.Find(shader));
            if (material.HasProperty("_Color")) material.color = color;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        #endregion // OBJECTS

        #region FIELDS

        private static void Set(UdonSharpBehaviour behaviour, params (string Name, object Value)[] fields)
        {
            var serialized = new SerializedObject(behaviour);
            foreach ((string name, object value) in fields)
            {
                SerializedProperty property = serialized.FindProperty(name);
                if (property == null) throw new Exception($"{behaviour.GetType().Name} has no field {name}.");
                switch (value)
                {
                    case Object reference: property.objectReferenceValue = reference; break;
                    case float number: property.floatValue = number; break;
                    case int number: property.intValue = number; break;
                    case bool on: property.boolValue = on; break;
                    case Vector2 vector: property.vector2Value = vector; break;
                    default: throw new Exception($"Can't set {name} to a {value.GetType().Name}.");
                }
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(behaviour);
        }

        private static void SetArray<T>(UdonSharpBehaviour behaviour, string name, List<T> values) where T : Object
        {
            var serialized = new SerializedObject(behaviour);
            SerializedProperty property = serialized.FindProperty(name);
            property.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(behaviour);
        }

        #endregion // FIELDS
    }
}
