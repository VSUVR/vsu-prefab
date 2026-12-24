using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace VSU.SaberOffset
{
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    [HelpURL("https://github.com/VSUVR/vsu-prefab#readme")]
    public class VSUSaberOffsetInstall : MonoBehaviour, IEditorOnly
    {
        [Serializable]
        public class MovedObject
        {
            public Transform target;
            public Transform originalParent;
            public int originalSiblingIndex;
            public bool activated;
        }

        public string version;
        public string generatedFolder;

        [Header("Objects")]
        public Transform leftRoot;
        public Transform rightRoot;
        public Transform leftMarker;
        public Transform rightMarker;
        public List<MovedObject> movedObjects = new List<MovedObject>();

        [Header("Animator and expressions")]
        public RuntimeAnimatorController fxController;
        public List<string> fxLayers = new List<string>();
        public List<string> fxParameters = new List<string>();
        public List<string> expressionParameters = new List<string>();
        public ScriptableObject menu;
        public ScriptableObject subMenu;

        [Header("Descriptor changes to revert")]
        public bool createdFxController;
        public bool enabledCustomLayers;
        public List<int> addedLayerTypes = new List<int>();
        public bool createdExpressions;
        public bool enabledCustomExpressions;

        [Header("Settings used")]
        public bool simple = true;
        public bool perHand;
        public float bladeStart;
        public float bladeLength;

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            DrawMarker(leftMarker);
            DrawMarker(rightMarker);
        }

        private void DrawMarker(Transform marker)
        {
            if (marker == null) return;
            Vector3 start = marker.position;
            Vector3 dir = marker.forward;
            float length = marker.lossyScale.z;
            Gizmos.color = new Color(0.6f, 0.6f, 0.6f, 1f);
            Gizmos.DrawLine(start - dir * bladeStart * marker.lossyScale.x, start);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, start + dir * length);
            Gizmos.DrawWireSphere(start, 0.01f * marker.lossyScale.x);
            Gizmos.color = Color.green;
            Gizmos.DrawLine(start, start + marker.up * 0.05f * marker.lossyScale.x);
        }
#endif
    }
}
