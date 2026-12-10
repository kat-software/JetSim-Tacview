
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// One row in the focus slot picker or in the graph's list of aircraft. Each list copies a template of it for as many rows
    /// as it needs, so every aircraft, ground unit and weapon gets one.
    /// </summary>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_ListRow : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [Tooltip("The focus slot picker the row is in. Leave it empty in the graph's list.")]
        [SerializeField] private TV_PlaybackControls controls;
        [Tooltip("The graph whose list of aircraft the row is in. Leave it empty in the slot picker.")]
        [SerializeField] private TV_Graph graph;
        [SerializeField] private Selectable button;
        [SerializeField] private TextMeshProUGUI label;
        [Tooltip("A strip in the side's colour.")]
        [SerializeField] private Graphic swatch;
        [Tooltip("Shown while the row is ticked. Optional.")]
        [SerializeField] private GameObject check;

        private int _index;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region ROW

        /// <remarks>Called by TV_PlaybackControls and TV_Graph.</remarks>
        internal void _Show(int index, string text, Color color, bool hasSwatch, bool ticked, bool usable)
        {
            _index = index;
            if (label && label.text != text) label.text = text;
            if (swatch)
            {
                swatch.enabled = hasSwatch;
                swatch.color = color;
            }
            if (check && check.activeSelf != ticked) check.SetActive(ticked);
            if (button) TV_Utils.SetInteractable(button, usable);
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Click()
        {
            if (graph) graph._ClickRow(_index);
            else if (controls) controls._PickRow(_index);
        }

        #endregion // ROW
    }
}
