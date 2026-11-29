using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRRefAssist;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>One row in the list of saved recordings. TV_SavedRecordings copies a template of it for each recording.</summary>
    [AddComponentMenu("/")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_SavedRecordingRow : UdonSharpBehaviour
    {
        #region VRRefAssist

        [SerializeField, HideInInspector] private TV_SavedRecordings savedRecordings_Singleton;

        #endregion // VRRefAssist

        #region PRIVATE FIELDS

        [Tooltip("The recording's name, when it started, how long it is, and who recorded it.")]
        [SerializeField] private TextMeshProUGUI label;
        [Tooltip("The recording's size, on the right.")]
        [SerializeField] private TextMeshProUGUI sizeLabel;
        [Tooltip("Coloured to show the selected row.")]
        [SerializeField] private Graphic background;
        [SerializeField] private Color normalColor = new Color(0.16f, 0.18f, 0.2f, 1f);
        [SerializeField] private Color selectedColor = new Color(0.25f, 0.42f, 0.62f, 1f);

        private int _index;

        #endregion // PRIVATE FIELDS

        ////////////////

        #region ROW

        /// <remarks>Called by TV_SavedRecordings.</remarks>
        internal void _Show(int index, string text, string size, bool selected)
        {
            _index = index;
            if (label) label.text = text;
            if (sizeLabel) sizeLabel.text = size;
            if (background) background.color = selected ? selectedColor : normalColor;
        }

        /// <remarks>Public due to UI events. Don't call this.</remarks>
        public void _Select() => savedRecordings_Singleton._SelectRow(_index);

        #endregion // ROW
    }
}
