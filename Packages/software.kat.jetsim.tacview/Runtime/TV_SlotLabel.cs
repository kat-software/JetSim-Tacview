
using TMPro;
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// The table's label for the aircraft in one of its focus slots, wherever you put it: in a cockpit, on a wall or beside
    /// the table. It's the table's own label, with the same lines, layout, colours and bars, and it follows the viewer's
    /// label preferences as the table's labels do.
    /// </summary>
    /// <remarks>
    /// It asks the table 30 times a second whether anything changed, and only writes the label when the slot, the table's
    /// frame or the preferences did. With the advantage shown, it's every frame the clock moves, as the table's labels'
    /// advantage is. It hides when the slot is empty or has a weapon in it, and when the table shows no
    /// label for that aircraft. Its size is the object's: it doesn't follow the table's text size or aircraft scale, and it
    /// doesn't turn to face the viewer.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Slot Label")]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_SlotLabel : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [Tooltip("The table whose label it shows: its TV_Player.")]
        [SerializeField] private TV_Player player;
        [Tooltip("Which focus slot's aircraft it shows.")]
        [SerializeField] private TV_FocusSlot slot;

        // The label, made like the table's by the builder.
        [SerializeField, HideInInspector] private GameObject label;
        [SerializeField, HideInInspector] private TextMeshPro text;
        [SerializeField, HideInInspector] private Transform textPlace; // The text's, which Udon can't get from it.
        [SerializeField, HideInInspector] private Transform panel;
        [SerializeField, HideInInspector] private Renderer panelRenderer;

        private const float _INTERVAL = 1f / 30f; // The table's labels' too.
        private const int _UNWRITTEN = int.MinValue; // Not any aircraft.

        private float _wait;
        private int _target = _UNWRITTEN;
        private int _pair;
        private int _revision;
        private float _time;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region UNITY

        private void OnEnable() => _target = _UNWRITTEN;

        private void Update()
        {
            float time = player.CurrentTime;
            bool moved = time != _time && player._LabelsShowAdvantage();
            _wait -= Time.deltaTime;
            if (_wait > 0f && !moved) return;
            _wait = _INTERVAL;
            int target = player.GetSlot((int)slot);
            int pair = player._GetLabelPair();
            int revision = player._GetLabelRevision();
            if (target == _target && pair == _pair && revision == _revision && !moved) return;
            _time = time;
            _target = target;
            _pair = pair;
            _revision = revision;
            player._WriteSlotLabel(target, label, text, textPlace, panel, panelRenderer);
        }

        #endregion // UNITY
    }
}
