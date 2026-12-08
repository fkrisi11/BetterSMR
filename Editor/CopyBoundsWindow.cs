#if UNITY_EDITOR

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomUnityTools
{
    // Copies the world-space rendering bounds of one renderer onto skinned mesh renderers, so the bounds
    // end up in the exact same place and size in the world regardless of the target's mesh, origin or scale.
    public class CopyBoundsWindow : EditorWindow
    {
        [SerializeField] private SkinnedMeshRenderer[] m_Targets;
        [SerializeField] private GameObject m_SourceObject;
        [SerializeField] private Renderer m_SourceRenderer;

        public static void Open(IEnumerable<SkinnedMeshRenderer> targets)
        {
            CopyBoundsWindow window = GetWindow<CopyBoundsWindow>(true, "Copy Bounds", true);
            window.m_Targets = targets.Where(t => t != null).ToArray();
            window.minSize = new Vector2(360, 200);
            window.Show();
        }

        private void OnGUI()
        {
            m_Targets = m_Targets?.Where(t => t != null).ToArray() ?? new SkinnedMeshRenderer[0];
            if (m_Targets.Length == 0)
            {
                EditorGUILayout.HelpBox("The renderers to copy to no longer exist. Close this window and open it again from the inspector.", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField("Copy to", m_Targets.Length == 1 ? m_Targets[0].name : m_Targets.Length + " renderers");
            EditorGUILayout.Space();

            EditorGUI.BeginChangeCheck();
            Object dropped = EditorGUILayout.ObjectField("Source Object", m_SourceObject, typeof(Object), true);
            if (EditorGUI.EndChangeCheck())
            {
                SetSource(dropped);
            }

            List<Renderer> candidates = GetCandidates();
            if (m_SourceObject != null)
            {
                if (candidates.Count == 0)
                {
                    EditorGUILayout.HelpBox("This object has no other renderers (children included).", MessageType.Info);
                }
                else
                {
                    if (!candidates.Contains(m_SourceRenderer)) m_SourceRenderer = candidates[0];

                    using (new EditorGUI.DisabledScope(candidates.Count == 1))
                    {
                        int index = candidates.IndexOf(m_SourceRenderer);
                        string[] names = candidates.Select(r => RendererLabel(r)).ToArray();
                        m_SourceRenderer = candidates[EditorGUILayout.Popup("Source Renderer", index, names)];
                    }
                }
            }

            if (m_SourceRenderer == null || !candidates.Contains(m_SourceRenderer)) return;

            Bounds world = m_SourceRenderer.bounds;
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.Vector3Field("World Center", world.center);
                EditorGUILayout.Vector3Field("World Size", world.size);
            }

            List<string> rotated = m_Targets.Where(t => !IsAxisAligned(GetBoundsSpace(t).inverse * GetBoundsSpace(m_SourceRenderer))).Select(t => t.name).ToList();
            if (rotated.Count > 0)
            {
                EditorGUILayout.HelpBox("Bounds are always aligned to the root bone's axes, so they can't be rotated on their own. The root bone of " + string.Join(", ", rotated) +
                    " is rotated differently from the source's, so its bounds will be the smallest box that still contains the source bounds.", MessageType.Warning);
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Apply Bounds", GUILayout.Height(28)))
            {
                Apply(m_SourceRenderer, m_Targets);
            }
        }

        private void SetSource(Object dropped)
        {
            m_SourceRenderer = null;
            m_SourceObject = null;

            if (dropped is GameObject go)
            {
                m_SourceObject = go;
            }
            else if (dropped is Component component)
            {
                m_SourceObject = component.gameObject;
                m_SourceRenderer = component as Renderer;
            }
        }

        private List<Renderer> GetCandidates()
        {
            if (m_SourceObject == null) return new List<Renderer>();
            return m_SourceObject.GetComponentsInChildren<Renderer>(true).Where(r => !m_Targets.Contains(r)).ToList();
        }

        private string RendererLabel(Renderer r)
        {
            string path = r.transform == m_SourceObject.transform ? r.name : AnimationUtility.CalculateTransformPath(r.transform, m_SourceObject.transform);
            // Popup treats '/' as a submenu separator.
            return path.Replace("/", " ∕ ") + " (" + r.GetType().Name + ")";
        }

        // The space a renderer's localBounds are expressed in: the root bone for skinned meshes, the transform otherwise.
        private static Matrix4x4 GetBoundsSpace(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr && smr.rootBone != null) return smr.rootBone.localToWorldMatrix;
            return r.transform.localToWorldMatrix;
        }

        private static bool IsAxisAligned(Matrix4x4 m)
        {
            for (int col = 0; col < 3; col++)
            {
                Vector3 axis = ((Vector3)m.GetColumn(col)).normalized;
                float max = Mathf.Max(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
                if (max < 0.9999f) return false;
            }
            return true;
        }

        public static Bounds CalculateBounds(Renderer source, SkinnedMeshRenderer target)
        {
            Matrix4x4 sourceToTarget = GetBoundsSpace(target).inverse * GetBoundsSpace(source);
            Bounds local = source.localBounds;

            Vector3 center = sourceToTarget.MultiplyPoint3x4(local.center);
            Vector3 extents = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                Vector3 axis = sourceToTarget.GetColumn(i) * local.extents[i];
                extents += new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
            }
            return new Bounds(center, extents * 2f);
        }

        public static void Apply(Renderer source, IEnumerable<SkinnedMeshRenderer> targets)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Copy Bounds");

            foreach (SkinnedMeshRenderer target in targets)
            {
                WriteLocalBounds(target, CalculateBounds(source, target));
            }

            Undo.CollapseUndoOperations(group);
            SceneView.RepaintAll();
        }

        // Writes the bounds through the serialized properties so the change is recorded for undo and prefab overrides.
        public static void WriteLocalBounds(SkinnedMeshRenderer target, Bounds bounds)
        {
            SerializedObject so = new SerializedObject(target);
            so.FindProperty("m_AABB.m_Center").vector3Value = bounds.center;
            so.FindProperty("m_AABB.m_Extent").vector3Value = bounds.extents;
            so.FindProperty("m_DirtyAABB").boolValue = false;
            so.ApplyModifiedProperties();
        }
    }
}

#endif
