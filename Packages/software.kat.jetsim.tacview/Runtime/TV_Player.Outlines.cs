
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <remarks>
    /// A white line around each aircraft, as Tacview draws. It's a child of the model with a mesh of its own, made on build:
    /// the model's edges, which its shader draws where they're the outline, and the model with smooth normals, which a second
    /// material pushes out to write the line's depth, so it also shows over aircraft further away. A third draws that again
    /// where the terrain is in front of it.
    /// </remarks>
    public partial class TV_Player
    {
        #region OUTLINES

        // Made by TV_OutlineBaker at build time.
        [SerializeField, HideInInspector] private GameObject[] outlineModels = new GameObject[0];
        [SerializeField, HideInInspector] private Mesh[] outlineMeshes = new Mesh[0];

        private const int _MODEL_QUEUE = 2995; // After the outlines, which models cover the inside of, and their depth.
        private const float _WEAPON_OUTLINE_MOST = 1000f; // Of half the length, which is no limit.
        private const float _OUTLINE_FADE = 5f; // Times as fast as its model, which it would show through.

        private Renderer[] _outlines = new Renderer[0]; // One per vehicle slot, under its model. Null if that has no mesh for it.
        private Color _outlineColor;
        private Material[] _earlyMaterials = new Material[0]; // Models' that are drawn before their outlines, such as opaque ones.
        private Material[] _lateMaterials = new Material[0]; // The same, drawn after them.
        private Material[] _outlineMaterials = new Material[0]; // Every aircraft's outline's, made from the prefab's.
        private Renderer[] _weaponOutlines = new Renderer[0];
        private Material[] _edgeSources = new Material[0]; // Weapons' materials,
        private Material[] _edgeCopies = new Material[0]; // and the same, fading at the edge of the view.
        private Material[] _weaponOutlineMaterials = new Material[0];

        /// <summary>Gives a vehicle slot's new model its outline.</summary>
        private void PrepareOutline(int vehicle, GameObject prefab)
        {
            _outlines[vehicle] = null;
            Renderer outlineRenderer = MakeOutline(_models[vehicle], prefab);
            if (!outlineRenderer) return;
            outlineRenderer.name = "Replay Outline " + vehicle;
            if (_outlineMaterials.Length == 0)
            {
                _outlineMaterials = outlineRenderer.materials;
                ApplyOutlineWidth();
                ApplyOutlines();
            }
            outlineRenderer.sharedMaterials = _outlineMaterials;
            _outlineColor = _outlineMaterials[0].GetColor("_Color");
            _outlines[vehicle] = outlineRenderer;
            outlineRenderer.gameObject.SetActive(true);
        }

        /// <summary>Gives a new missile or bomb its outline.</summary>
        private void AddWeaponOutline(GameObject model, GameObject prefab)
        {
            DrawAfterOutlines(model.GetComponentsInChildren<Renderer>(true));
            Renderer outlineRenderer = MakeOutline(model.transform, prefab);
            if (!outlineRenderer) return;
            outlineRenderer.name = "Replay Weapon Outline";
            if (_weaponOutlineMaterials.Length == 0)
            {
                _weaponOutlineMaterials = outlineRenderer.materials;
                foreach (Material material in _weaponOutlineMaterials) AddCutMaterial(material);
                ApplyOutlineWidth();
                ApplyOutlines();
            }
            outlineRenderer.sharedMaterials = _weaponOutlineMaterials;
            int count = _weaponOutlines.Length;
            var grown = new Renderer[count + 1];
            _weaponOutlines.CopyTo(grown, 0);
            grown[count] = outlineRenderer;
            _weaponOutlines = grown;
            outlineRenderer.gameObject.SetActive(true);
        }

        /// <summary>
        /// Has a weapon's materials fade out at the edge of the view, if they can. Weapons share the copies, as with the
        /// queues, so they're still drawn together.
        /// </summary>
        private void FadeAtEdge(Renderer[] renderers)
        {
            foreach (Renderer weaponRenderer in renderers)
            {
                Material[] materials = weaponRenderer.sharedMaterials;
                int count = materials.Length;
                bool changed = false;
                bool missing = false;
                for (int m = 0; m < count; m++)
                {
                    if (!materials[m] || !materials[m].HasProperty("_TableView")) continue;
                    changed = true;
                    if (System.Array.IndexOf(_edgeSources, materials[m]) < 0) missing = true;
                }
                if (!changed) continue;

                Material[] copies = missing ? weaponRenderer.materials : null;
                for (int m = 0; m < count; m++)
                {
                    Material material = materials[m];
                    if (!material || !material.HasProperty("_TableView")) continue;
                    int index = System.Array.IndexOf(_edgeSources, material);
                    if (index < 0)
                    {
                        index = _edgeSources.Length;
                        var sources = new Material[index + 1];
                        var edges = new Material[index + 1];
                        _edgeSources.CopyTo(sources, 0);
                        _edgeCopies.CopyTo(edges, 0);
                        sources[index] = material;
                        edges[index] = copies[m];
                        _edgeSources = sources;
                        _edgeCopies = edges;
                        AddCutMaterial(copies[m]);
                    }
                    materials[m] = _edgeCopies[index];
                }
                weaponRenderer.sharedMaterials = materials;
            }
        }

        /// <summary>A model's outline, under it, or null if it has no mesh for one.</summary>
        private Renderer MakeOutline(Transform model, GameObject prefab)
        {
            if (!outlinePrefab) return null;
            int index = System.Array.IndexOf(outlineModels, prefab);
            if (index < 0) return null;
            GameObject outline = Instantiate(outlinePrefab);
            outline.GetComponent<MeshFilter>().sharedMesh = outlineMeshes[index];
            outline.transform.SetParent(model, false);
            outline.transform.localPosition = Vector3.zero;
            outline.transform.localRotation = Quaternion.identity;
            outline.transform.localScale = Vector3.one;
            return outline.GetComponent<MeshRenderer>();
        }

        /// <summary>
        /// Has a vehicle slot's new model drawn after the outlines, whatever its materials' queues. Models share the copies,
        /// which are the first model's own, since Udon can't make a material.
        /// </summary>
        private void DrawAfterOutlines(Renderer[] renderers)
        {
            if (!outlinePrefab) return;
            foreach (Renderer modelRenderer in renderers)
            {
                Material[] materials = modelRenderer.sharedMaterials;
                int count = materials.Length;
                bool changed = false;
                bool missing = false;
                for (int m = 0; m < count; m++)
                {
                    if (!materials[m] || materials[m].renderQueue >= _MODEL_QUEUE) continue;
                    changed = true;
                    if (System.Array.IndexOf(_earlyMaterials, materials[m]) < 0) missing = true;
                }
                if (!changed) continue;

                Material[] copies = missing ? modelRenderer.materials : null;
                for (int m = 0; m < count; m++)
                {
                    Material material = materials[m];
                    if (!material || material.renderQueue >= _MODEL_QUEUE) continue;
                    int index = System.Array.IndexOf(_earlyMaterials, material);
                    if (index < 0) index = AddLateMaterial(material, copies[m]);
                    materials[m] = _lateMaterials[index];
                }
                modelRenderer.sharedMaterials = materials;
            }
        }

        private int AddLateMaterial(Material material, Material copy)
        {
            int count = _earlyMaterials.Length;
            var early = new Material[count + 1];
            var late = new Material[count + 1];
            _earlyMaterials.CopyTo(early, 0);
            _lateMaterials.CopyTo(late, 0);
            copy.renderQueue = _MODEL_QUEUE;
            early[count] = material;
            late[count] = copy;
            _earlyMaterials = early;
            _lateMaterials = late;
            return count;
        }

        /// <summary>Off, their materials draw nothing but the model where the terrain is in front of it.</summary>
        private void ApplyOutlines()
        {
            foreach (Material material in _outlineMaterials)
                if (material.HasProperty("_On")) material.SetFloat("_On", _outlined ? 1f : 0f);
            foreach (Material material in _weaponOutlineMaterials)
                if (material.HasProperty("_On")) material.SetFloat("_On", _outlined ? 1f : 0f);
        }

        /// <summary>A thicker line may be more of a small aircraft too. A weapon's is always as thick, or it would be too thin to see.</summary>
        private void ApplyOutlineWidth()
        {
            foreach (Material material in _outlineMaterials)
            {
                material.SetFloat("_Pixels", _outlinePixels);
                material.SetFloat("_Most", _OUTLINE_MOST * Mathf.Max(_outlinePixels / _USUAL_OUTLINE, 1f));
            }
            foreach (Material material in _weaponOutlineMaterials)
            {
                material.SetFloat("_Pixels", _outlinePixels);
                material.SetFloat("_Most", _WEAPON_OUTLINE_MOST);
            }
        }

        private void SetOutlineAlpha(int vehicle, float alpha)
        {
            Renderer outline = _outlines[vehicle];
            if (!outline) return;
            Color color = _outlineColor;
            color.a *= Mathf.Max(1f - (1f - alpha) * _OUTLINE_FADE, 0f);
            _propertyBlock.Clear();
            _propertyBlock.SetColor("_Color", color);
            Color side = _sideColors[vehicle];
            side.a *= alpha;
            _propertyBlock.SetColor("_Side", side);
            _propertyBlock.SetFloat(_vehicleId, _placed[vehicle] ? vehicle : -1f);
            outline.SetPropertyBlock(_propertyBlock);
            _propertyBlock.Clear();
        }

        #endregion // OUTLINES
    }
}
