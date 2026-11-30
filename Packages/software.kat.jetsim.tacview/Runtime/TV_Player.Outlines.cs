
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A white line around each aircraft, as Tacview draws. It's a child of the model with a mesh of its own, made on build:
    /// the model's edges, which its shader draws where they're the outline, and the model with smooth normals, which a second
    /// material pushes out to write the line's depth, so it also shows over aircraft further away.
    /// </remarks>
    public partial class TV_Player
    {
        #region OUTLINES

        // Made by TV_OutlineBaker at build time.
        [SerializeField, HideInInspector] private GameObject[] outlineModels = new GameObject[0];
        [SerializeField, HideInInspector] private Mesh[] outlineMeshes = new Mesh[0];

        private const float _OUTLINE_FADE = 5f; // Times as fast as its model, which it would show through.

        private Renderer[] _outlines = new Renderer[0]; // One per vehicle slot, under its model. Null if that has no mesh for it.
        private Color _outlineColor;
        private Material[] _outlineMaterials = new Material[0]; // Every outline's, made from the prefab's.

        /// <summary>Gives a vehicle slot's new model its outline.</summary>
        private void PrepareOutline(int vehicle, GameObject prefab)
        {
            _outlines[vehicle] = null;
            if (!outlinePrefab) return;
            int index = System.Array.IndexOf(outlineModels, prefab);
            if (index < 0) return;
            GameObject outline = Instantiate(outlinePrefab);
            outline.name = "Replay Outline " + vehicle;
            outline.GetComponent<MeshFilter>().sharedMesh = outlineMeshes[index];
            outline.transform.SetParent(_models[vehicle], false);
            outline.transform.localPosition = Vector3.zero;
            outline.transform.localRotation = Quaternion.identity;
            outline.transform.localScale = Vector3.one;
            Renderer outlineRenderer = outline.GetComponent<MeshRenderer>();
            if (_outlineMaterials.Length == 0)
            {
                _outlineMaterials = outlineRenderer.materials;
                ApplyOutlineWidth();
            }
            outlineRenderer.sharedMaterials = _outlineMaterials;
            _outlineColor = _outlineMaterials[0].GetColor("_Color");
            _outlines[vehicle] = outlineRenderer;
            outline.SetActive(_outlined);
        }

        private void ApplyOutlines()
        {
            foreach (Renderer outline in _outlines)
                if (outline) outline.gameObject.SetActive(_outlined);
        }

        /// <summary>A thicker line may be more of a small aircraft too.</summary>
        private void ApplyOutlineWidth()
        {
            foreach (Material material in _outlineMaterials)
            {
                material.SetFloat("_Pixels", _outlinePixels);
                material.SetFloat("_Most", _OUTLINE_MOST * Mathf.Max(_outlinePixels / _USUAL_OUTLINE, 1f));
            }
        }

        private void SetOutlineAlpha(int vehicle, float alpha)
        {
            Renderer outline = _outlines[vehicle];
            if (!outline) return;
            Color color = _outlineColor;
            color.a *= Mathf.Max(1f - (1f - alpha) * _OUTLINE_FADE, 0f);
            _propertyBlock.SetColor("_Color", color);
            outline.SetPropertyBlock(_propertyBlock);
        }

        #endregion // OUTLINES
    }
}
