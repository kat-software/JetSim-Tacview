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
    /// The prefab is made from code so it stays in step with the behaviours. It's built in a temporary scene opened
    /// beside the open one, which is active only while it builds, so the open scene isn't touched. Build it in the
    /// oldest Unity the package supports, so it serializes for that version.
    /// </remarks>
    internal static class TV_TableBuilder
    {
        private const string _FOLDER = "Packages/software.kat.jetsim.tacview/Prefabs/";
        public const string _PREFAB_PATH = _FOLDER + "Tacview Table.prefab";
        private const int _UI_LAYER = 17; // As the Tacview prefab's menu, so players' hands reach it.
        private const float _UI_SCALE = 0.001f; // A millimetre a pixel.
        private const int _ZONE_LAYER = 2; // Ignore Raycast, so it isn't in the way of hands and lasers.
        private const float _ZONE_SIZE = 10f;

        private static readonly List<Selectable> _locked = new List<Selectable>();

        [MenuItem("KatSoftware/JetSim/Tacview/Rebuild Table Prefab", priority = 200)]
        public static void Build()
        {
            // New objects go to the active scene, so a temporary one is active while it builds.
            Scene open = SceneManager.GetActiveScene();
            Scene temporary = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(temporary);
            _locked.Clear();
            try
            {
                GameObject root = BuildTable();
                PrefabUtility.SaveAsPrefabAsset(root, _PREFAB_PATH);
                Debug.Log("[Tacview] Built " + _PREFAB_PATH);
            }
            finally
            {
                if (open.IsValid()) SceneManager.SetActiveScene(open);
                EditorSceneManager.CloseScene(temporary, true);
            }
        }

        private static GameObject BuildTable()
        {
            GameObject root = Make("Tacview Table", null);

            // The table top, and the map root on it, where the world creator puts their map model.
            GameObject tableObject = Make("Table", root.transform);
            tableObject.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            var table = Add<TV_Table>(tableObject);
            GameObject surface = Primitive("Surface", "Cube.fbx", tableObject.transform, MakeMaterial("TV_Table", "Standard", new Color(0.18f, 0.2f, 0.22f, 1f)));
            surface.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            surface.transform.localScale = new Vector3(1.6f, 0.04f, 1.6f);
            surface.AddComponent<BoxCollider>();
            GameObject map = Make("Map", tableObject.transform);
            Set(table, ("mapRoot", map.transform), ("scale", 12500f), ("mapHalfSize", new Vector2(10000f, 10000f)));

            // The player, with the things it copies for each vehicle, missile, explosion and tracer system.
            GameObject playerObject = Make("Player", root.transform);
            var player = Add<TV_Player>(playerObject);
            GameObject templates = Make("Templates", playerObject.transform);
            Material modelMaterial = MakeMaterial("TV_Model", "KatSoftware/JetSim/Tacview/Fade", new Color(0.85f, 0.88f, 0.9f, 1f));
            // Drawn together, before the labels. At the same queue they'd alternate by distance, a draw call each.
            modelMaterial.enableInstancing = true;
            modelMaterial.renderQueue = 2999;
            Material explosionMaterial = MakeMaterial("TV_Explosion", "KatSoftware/JetSim/Tacview/Fade", new Color(1f, 0.55f, 0.1f, 1f));
            explosionMaterial.enableInstancing = true;
            GameObject fallback = Template(Primitive("Fallback Model", "Cube.fbx", templates.transform, modelMaterial), new Vector3(0.024f, 0.004f, 0.03f));
            GameObject missile = Template(Primitive("Missile Model", "Cube.fbx", templates.transform, modelMaterial), new Vector3(0.003f, 0.003f, 0.012f));
            GameObject bomb = Template(Primitive("Bomb Model", "Cube.fbx", templates.transform, modelMaterial), new Vector3(0.004f, 0.004f, 0.008f));
            GameObject explosion = Template(Primitive("Explosion", "Sphere.fbx", templates.transform,
                explosionMaterial), Vector3.one);
            GameObject label = Make("Label", templates.transform);
            var labelText = label.AddComponent<TextMeshPro>();
            labelText.fontSize = 0.12f;
            labelText.alignment = TextAlignmentOptions.Center;
            labelText.rectTransform.sizeDelta = new Vector2(0.2f, 0.04f);
            label.SetActive(false);
            ParticleSystem tracers = Tracers(templates.transform);
            GameObject feed = Make("Kill Feed", root.transform);
            feed.transform.localPosition = new Vector3(0f, 1.35f, 0.85f);
            var feedText = feed.AddComponent<TextMeshPro>();
            feedText.fontSize = 0.6f;
            feedText.alignment = TextAlignmentOptions.Bottom;
            feedText.rectTransform.sizeDelta = new Vector2(1.6f, 0.4f);
            Set(player, ("table", table), ("fallbackModel", fallback), ("labelPrefab", label), ("labelHeight", 0.015f), ("explosionPrefab", explosion),
                ("tracerPrefab", tracers), ("missileModel", missile), ("bombModel", bomb), ("killFeedText", feedText));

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

            GameObject canvas = BuildUI(root.transform, controls, saved, loader);

            // Around the table. Away from it, the table does nothing, and the UI is off until someone comes.
            GameObject zoneObject = Make("Zone", root.transform);
            zoneObject.layer = _ZONE_LAYER;
            var zoneCollider = zoneObject.AddComponent<BoxCollider>();
            zoneCollider.isTrigger = true;
            zoneCollider.size = new Vector3(_ZONE_SIZE, 4f, _ZONE_SIZE);
            zoneCollider.center = new Vector3(0f, 2f, 0f);
            var zone = Add<TV_TableZone>(zoneObject);
            Set(zone, ("zone", zoneCollider), ("controls", controls));
            canvas.SetActive(false);
            Set(share, ("controls", controls));
            Set(saved, ("controls", controls), ("detailsReader", detailsReader));
            Set(loader, ("controls", controls));
            Set(controls, ("player", player), ("share", share), ("savedRecordings", saved), ("zone", zone), ("uiRoot", canvas));
            SetArray(controls, "lockedSelectables", _locked);
            return root;
        }

        #region UI

        private static GameObject BuildUI(Transform root, TV_PlaybackControls controls, TV_SavedRecordings saved, TV_UrlLoader loader)
        {
            // One canvas at the table's near edge, leaning back: playback on the left, saving and loading on the right.
            GameObject canvasObject = Make("Table UI", root, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(VRCUiShape));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var canvasRect = (RectTransform)canvasObject.transform;
            canvasRect.sizeDelta = new Vector2(1500f, 700f);
            canvasRect.localScale = Vector3.one * _UI_SCALE;
            canvasRect.localPosition = new Vector3(0f, 1.1f, -0.95f);
            canvasRect.localRotation = Quaternion.Euler(30f, 0f, 0f);
            MakeImage(canvasObject.transform, "Background", 0f, 0f, 1500f, 700f, new Color(0.08f, 0.09f, 0.1f, 0.92f));

            Transform c = canvasObject.transform;
            UdonBehaviour playback = Udon(controls);

            TextMeshProUGUI time = MakeText(c, "Time", "0:00 / 0:00", 20f, 20f, 220f, 40f, 30f);
            TextMeshProUGUI speed = MakeText(c, "Speed", "1×", 250f, 20f, 100f, 40f, 30f);
            GameObject lockedText = MakeText(c, "Locked Indicator", "Locked", 370f, 20f, 140f, 40f, 26f).gameObject;
            GameObject unlockedText = MakeText(c, "Unlocked Indicator", "Unlocked", 370f, 20f, 140f, 40f, 26f).gameObject;
            GameObject previewText = MakeText(c, "Preview Indicator", "Preview: only you see this", 510f, 20f, 250f, 40f, 22f).gameObject;

            Slider timeline = MakeSlider(c, "Timeline", 20f, 70f, 740f, 30f, playback, "_OnTimelineChanged", true);
            _locked.Add(timeline);
            var marks = (RectTransform)Make("Marks", timeline.transform, typeof(RectTransform)).transform;
            Stretch(marks);
            GameObject killMark = Mark(marks, "Kill Mark", new Color(0.95f, 0.25f, 0.2f, 1f));
            GameObject takeOffMark = Mark(marks, "Take-off Mark", new Color(0.3f, 0.8f, 0.4f, 1f));
            GameObject landingMark = Mark(marks, "Landing Mark", new Color(0.3f, 0.6f, 0.95f, 1f));

            var trimHandles = Make("Trim", c, typeof(RectTransform));
            Stretch((RectTransform)trimHandles.transform);
            Slider trimStart = MakeSlider(trimHandles.transform, "Trim Start", 20f, 112f, 740f, 22f, playback, "_OnTrimChanged", true);
            Slider trimEnd = MakeSlider(trimHandles.transform, "Trim End", 20f, 140f, 740f, 22f, playback, "_OnTrimChanged", true);
            trimEnd.SetValueWithoutNotify(1f);
            TextMeshProUGUI trimText = MakeText(trimHandles.transform, "Trim Text", "", 20f, 166f, 740f, 30f, 22f);

            string[] firstRow = { "Restart", "Play / Pause", "Slower", "Faster", "Previous Kill", "Next Kill" };
            string[] firstEvents = { "_Restart", "_TogglePlay", "_Slower", "_Faster", "_PreviousKill", "_NextKill" };
            for (int i = 0; i < firstRow.Length; i++) _locked.Add(MakeButton(c, firstRow[i], 20f + i * 125f, 210f, 115f, 56f, playback, firstEvents[i]));
            Button shown = MakeButton(c, "Show / Hide", 20f, 280f, 140f, 56f, playback, "_ToggleShown");
            Button lockButton = MakeButton(c, "Lock / Unlock", 170f, 280f, 140f, 56f, playback, "_ToggleLock");
            Button preview = MakeButton(c, "Preview", 320f, 280f, 140f, 56f, playback, "_TogglePreview");
            Button playForEveryone = MakeButton(c, "Play for Everyone", 470f, 280f, 140f, 56f, playback, "_PlayForEveryone");
            Button export = MakeButton(c, "Export to Log", 620f, 280f, 140f, 56f, playback, "_ExportToLog");
            _locked.Add(shown);
            _locked.Add(lockButton);
            _locked.Add(playForEveryone);

            TextMeshProUGUI status = MakeText(c, "Status", "", 20f, 350f, 740f, 40f, 24f);
            GameObject progress = Make("Progress", c, typeof(RectTransform));
            Stretch((RectTransform)progress.transform);
            TextMeshProUGUI progressText = MakeText(progress.transform, "Progress Text", "", 20f, 400f, 740f, 30f, 22f);
            Slider progressBar = MakeSlider(progress.transform, "Progress Bar", 20f, 434f, 740f, 22f, null, null, false);

            MakeText(c, "Zoom Label", "Zoom", 20f, 480f, 90f, 40f, 26f);
            Slider zoom = MakeSlider(c, "Zoom", 110f, 485f, 550f, 30f, playback, "_OnZoomChanged", true);
            TextMeshProUGUI zoomText = MakeText(c, "Zoom Text", "1×", 680f, 480f, 80f, 40f, 26f);

            Set(controls, ("timeline", timeline), ("timeText", time), ("speedText", speed), ("zoomSlider", zoom), ("zoomText", zoomText), ("lockedIndicator", lockedText), ("unlockedIndicator", unlockedText),
                ("previewIndicator", previewText), ("previewButton", preview), ("trimStartSlider", trimStart), ("trimEndSlider", trimEnd),
                ("trimHandles", trimHandles), ("trimText", trimText), ("playForEveryoneButton", playForEveryone), ("statusText", status),
                ("marksRoot", marks), ("killMark", killMark), ("takeOffMark", takeOffMark), ("landingMark", landingMark), ("exportButton", export),
                ("progressBar", progressBar), ("progressRoot", progress), ("progressText", progressText));

            // Saved recordings: whose, a scrolling list of them beside the selected one's details, and what to do with it.
            UdonBehaviour saving = Udon(saved);
            TextMeshProUGUI owner = MakeText(c, "Owner", "Your recordings", 790f, 20f, 690f, 40f, 28f);
            MakeButton(c, "< Player", 790f, 64f, 190f, 44f, saving, "_PreviousOwner");
            MakeButton(c, "Player >", 990f, 64f, 190f, 44f, saving, "_NextOwner");
            RectTransform listContent = MakeList(c, "Recordings", 790f, 116f, 380f, 330f);
            TV_SavedRecordingRow row = MakeRow(listContent, saved);
            MakeImage(c, "Details Background", 1180f, 116f, 300f, 330f, new Color(0.11f, 0.12f, 0.14f, 1f)).raycastTarget = false;
            TextMeshProUGUI details = MakeText(c, "Details", "", 1192f, 124f, 276f, 314f, 20f);
            details.alignment = TextAlignmentOptions.TopLeft;
            details.enableWordWrapping = true;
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

            // Last, so it covers everything else while it asks.
            MakeSaveAs(c, saved, saving, 1500f, 700f);
            MakeModal(c, saved, saving, 1500f, 700f);

            foreach (Transform t in canvasObject.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = _UI_LAYER;
            return canvasObject;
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
            scroll.scrollSensitivity = 20f;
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
            size.alignment = TextAlignmentOptions.MidlineRight;
            var row = Add<TV_SavedRecordingRow>(go);
            Set(row, ("savedRecordings_Singleton", saved), ("label", label), ("sizeLabel", size), ("background", background));
            UnityEventTools.AddStringPersistentListener(go.GetComponent<Button>().onClick, Udon(row).SendCustomEvent, "_Select");
            go.SetActive(false);
            return row;
        }

        /// <summary>A window over the whole UI that asks for a recording's name.</summary>
        private static void MakeSaveAs(Transform parent, TV_SavedRecordings saved, UdonBehaviour saving, float width, float height)
        {
            Image shade = MakeImage(parent, "Save As Window", 0f, 0f, width, height, new Color(0f, 0f, 0f, 0.7f)); // Blocks clicks behind it.
            Image panel = MakeImage(shade.transform, "Save As Panel", (width - 620f) / 2f, (height - 250f) / 2f, 620f, 250f, new Color(0.14f, 0.15f, 0.17f, 1f));
            MakeText(panel.transform, "Title", "Save As", 30f, 20f, 560f, 40f, 28f);
            TMP_InputField field = MakeNameField(panel.transform, "Name", 30f, 76f, 560f, 56f);
            MakeText(panel.transform, "Limit", "Up to " + TV_SavedRecordings._MAX_NAME + " characters", 30f, 134f, 560f, 28f, 18f).color = new Color(1f, 1f, 1f, 0.55f);
            MakeButton(panel.transform, "Cancel", 60f, 176f, 230f, 56f, saving, "_SaveAsCancel");
            Button confirm = MakeButton(panel.transform, "Save", 330f, 176f, 230f, 56f, saving, "_SaveAsConfirm");
            confirm.GetComponent<Image>().color = new Color(0.22f, 0.42f, 0.62f, 1f);
            Set(saved, ("saveAsRoot", shade.gameObject), ("nameField", field));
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

            var fillArea = (RectTransform)Make("Fill Area", go.transform, typeof(RectTransform)).transform;
            Stretch(fillArea);
            Image fill = MakeImage(fillArea, "Fill", 0f, 0f, 0f, 0f, new Color(0.35f, 0.6f, 0.9f, 1f));
            Stretch(fill.rectTransform);

            var handleArea = (RectTransform)Make("Handle Slide Area", go.transform, typeof(RectTransform)).transform;
            Stretch(handleArea);
            Image handle = MakeImage(handleArea, "Handle", 0f, 0f, 0f, 0f, new Color(0.9f, 0.92f, 0.95f, 1f));
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);
            handle.rectTransform.sizeDelta = new Vector2(14f, 0f);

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
            text.alignment = TextAlignmentOptions.MidlineLeft;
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
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = MakeMaterial("TV_Tracer", "Sprites/Default", Color.white);
            go.SetActive(false);
            return system;
        }

        /// <summary>A material asset next to the prefab, made once and kept, so a world creator's edits to it stay.</summary>
        private static Material MakeMaterial(string name, string shader, Color color)
        {
            string path = _FOLDER + "Materials/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;
            if (!AssetDatabase.IsValidFolder(_FOLDER + "Materials")) AssetDatabase.CreateFolder(_FOLDER.TrimEnd('/'), "Materials");
            var material = new Material(Shader.Find(shader)) { color = color };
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
