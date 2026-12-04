
using UdonSharp;
using UnityEngine;

namespace KatSoftware.JetSim.Tacview.Runtime
{
    /// <summary>
    /// A scaled-down map of the world that TV_Player replays recordings on.
    /// </summary>
    /// <remarks>
    /// Replay models become children of the map root, so moving or rotating the map moves the replay with it.
    /// A world position maps to the local position <c>(worldPosition - worldCentre) / scale</c> under the map root.
    /// </remarks>
    [AddComponentMenu("KatSoftware/JetSim/Tacview/Table")]
    [DisallowMultipleComponent]
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class TV_Table : UdonSharpBehaviour
    {
        #region PRIVATE FIELDS

        [Tooltip("The map model's root. Leave it empty to use this object.")]
        [SerializeField] private Transform mapRoot;
        [Tooltip("The world point that sits at the map root, as the recorder sees it: without the floating origin offset.")]
        [SerializeField] private Vector3 worldCentre;
        [Tooltip("World metres per unit of the map root, so 2000 makes a 1:2000 map when the map root isn't scaled.")]
        [SerializeField] private float scale = 2000f;
        [Tooltip("Half the map's size in world metres, along world X and Z. Models outside it are hidden.")]
        [SerializeField] private Vector2 mapHalfSize = new Vector2(10000f, 10000f);
        [Tooltip("What's on the map, such as terrain, in world metres: as if its origin was the world's. It's scaled and moved with the zoom. Materials with the Map shader are cut off at the table's edges. Optional.")]
        [SerializeField] private Transform mapContent;
        [Tooltip("How far from its middle the table shows things, in metres: everything fades out at its edge. Players can't change it, so design the room around it. The table's zone reaches one and a half times as far.")]
        [SerializeField] private float viewRadius = 10f;

        [Header("Terrain")]
        [Tooltip("Makes the terrain for the map content from the world, on build if there's none yet. Make it again with the button below after changing the world.")]
        [SerializeField] private bool bakeTerrain = true;
        [Tooltip("The layers with the ground. Things with a Rigidbody are left out.")]
        [SerializeField] private LayerMask terrainLayers = 1 | 1 << 11;
        [Tooltip("Heights along each side. 160 is about 50 000 triangles.")]
        [SerializeField] private int terrainResolution = 96;
        [Tooltip("Pixels along each side of the picture on it.")]
        [SerializeField] private int terrainTextureSize = 2048;

        private const float _MIN_VIEW_RADIUS = 1f; // At least enough to stand at the table's UI.

        #endregion // PRIVATE FIELDS

        #region FIELD VALIDATION

        private void OnValidate()
        {
            scale = Mathf.Max(scale, 0.001f);
            mapHalfSize = Vector2.Max(mapHalfSize, Vector2.zero);
            viewRadius = Mathf.Max(viewRadius, _MIN_VIEW_RADIUS);
            terrainResolution = Mathf.Clamp(terrainResolution, 2, 255);
            terrainTextureSize = Mathf.Clamp(terrainTextureSize, 64, 8192);
        }

        #endregion // FIELD VALIDATION

        ////////////////

        #region TABLE

        public Transform MapRoot => mapRoot ? mapRoot : transform;
        public Vector3 WorldCentre => worldCentre;
        public float Scale => scale;
        public Vector2 MapHalfSize => mapHalfSize;

        public Transform MapContent => mapContent;
        public float ViewRadius => viewRadius;

        #endregion // TABLE

        #region EDITOR

#if !COMPILER_UDONSHARP && UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            // The map's bounds, from sea level to 10 km up.
            Gizmos.matrix = MapRoot.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            Vector3 size = new Vector3(mapHalfSize.x * 2f, 10000f, mapHalfSize.y * 2f) / scale;
            Gizmos.DrawWireCube(new Vector3(0f, size.y / 2f - worldCentre.y / scale, 0f), size);
        }
#endif

        #endregion // EDITOR
    }
}
