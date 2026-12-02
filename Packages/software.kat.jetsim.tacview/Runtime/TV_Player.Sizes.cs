
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>How the viewer wants things to look: how big labels, aircraft, weapons, explosions and trails are, the outline, and how strong trails are.</remarks>
    public partial class TV_Player
    {
        #region SIZES

        private const float _LEAST_SCALE = 1f / 600f; // Of real size, that enlarged objects keep. A 15 m jet is 25 mm on the table.
        private const float _LABEL_RISE = 0.35f; // Of half the span, that a label is above its aircraft at least.
        private const float _OUTLINE_MOST = 0.12f; // Of half the length, at the usual thickness. See TV_Outline.cginc.
        private const float _USUAL_OUTLINE = 1.5f; // Pixels.

        private bool _enlarges;
        private float _labelScale = 1f;
        private float _preferredScale = 1f;
        private float _outlinePixels = _USUAL_OUTLINE;
        private bool _outlined = true;
        private float _trailOpacity = 0.95f; // Next to the aircraft. It fades from there.
        private float _objectScale = 1f; // Times real size.

        /// <remarks>Called by TV_Preferences.</remarks>
        internal void _SetDisplay(bool outlined, float outlinePixels, float objectScale, bool enlarges, float labelScale, float trailOpacity)
        {
            if (trailOpacity != _trailOpacity)
            {
                bool hadTrails = _trailOpacity > 0f;
                _trailOpacity = trailOpacity;
                if (hadTrails != trailOpacity > 0f) ApplyTrailsShown();
                if (hadTrails != trailOpacity > 0f && _isLoaded && _awake)
                {
                    HideWeaponTrails();
                    _trackTime = float.PositiveInfinity; // Goes through the weapons again, since some only have a trail left.
                    ApplyWeapons();
                }
                if (_ribbonRoot) _ribbonMaterial.SetFloat("_Alpha", trailOpacity);
            }
            if (outlined != _outlined)
            {
                _outlined = outlined;
                ApplyOutlines();
            }
            if (outlinePixels != _outlinePixels)
            {
                _outlinePixels = outlinePixels;
                ApplyOutlineWidth();
            }
            bool labels = labelScale != _labelScale || objectScale != _preferredScale;
            _labelScale = labelScale;
            if (objectScale == _preferredScale && enlarges == _enlarges)
            {
                if (labels) ScaleAllLabels();
                return;
            }
            _preferredScale = objectScale;
            _enlarges = enlarges;
            if (labels) ScaleAllLabels();
            ApplyView(); // As a zoom does, since everything that has a size is placed again.
        }

        private void ScaleAllLabels()
        {
            foreach (Transform label in _labels)
                if (label) ScaleLabel(label);
            ScaleLinkLabels();
        }

        /// <summary>
        /// Enlarged objects keep a least size on the table, so zooming out doesn't shrink them any further. Zoomed in past
        /// that, they're their real size again. The viewer's own scale is on top of either.
        /// </summary>
        private void UpdateObjectScale()
        {
            float scale = modelScale;
            if (_enlarges) scale = Mathf.Max(scale, _LEAST_SCALE / _inverseScale);
            _objectScale = scale * _preferredScale;
        }

        /// <summary>Labels are as much bigger as the aircraft are, by the viewer's Scale, on top of their own text size.</summary>
        private void ScaleLabel(Transform label) => label.localScale = labelPrefab.transform.localScale * (_labelScale * _preferredScale);

        #endregion // SIZES
    }
}
