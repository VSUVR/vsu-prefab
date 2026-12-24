using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;

namespace VSU.SaberOffset.Editor
{
    public static class SaberTricks
    {
        public const string Contacts = "VSU Trick";
        public const string Throw = "Throw";
        public const string Spin = "Spin";
        public const string World = "World";

        public const string ParamPrefix = "VSU/Trick";
        private const string TagPrefix = "VSU.Trick2";
        private const string ScaleSuffix = "_SenderLossyScale";

        private const float ContactRadius = 0.3f;
        private const float PositionLimit = 64f;
        private const float PositionScale = 80f;
        private const float AngleScale = 360f;
        private const float ThrowTime = 0.08f;
        private const float ReturnTime = 0.1f;
        private const float SettleTime = 0.1f;

#if VSU_TRICKS
        public static readonly bool Supported = true;
#else
        public static readonly bool Supported = false;
#endif

        private static readonly bool[] Sides = { true, false };
        private static readonly string[] Parts = { "Pos", "Rot" };

        public static string PosParam(bool left) => ParamPrefix + "Pos" + SaberOffsetNames.Hand(left);
        public static string RotParam(bool left) => ParamPrefix + "Rot" + SaberOffsetNames.Hand(left);
        public static string ScaleParam(string param, string axis) => param + ScaleSuffix + axis;

        public static Transform WorldAnchor(string folder)
        {
            string path = folder + "/" + World + ".prefab";
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset != null) return asset.transform;
            var temp = new GameObject(World);
            try
            {
                return PrefabUtility.SaveAsPrefabAsset(temp, path).transform;
            }
            finally
            {
                Object.DestroyImmediate(temp);
            }
        }

        public static Transform BuildNodes(Transform world, Transform frame, float bladeStart, float grip, string undoName)
        {
            Transform thrown = SaberOffsetInstaller.Child(frame, Throw);
            Undo.RecordObject(thrown, undoName);
            thrown.localPosition = new Vector3(0f, 0f, bladeStart);
            thrown.localRotation = Quaternion.identity;
            thrown.localScale = Vector3.one;
            var parent = thrown.GetComponent<VRCParentConstraint>();
            if (parent == null) parent = Undo.AddComponent<VRCParentConstraint>(thrown.gameObject);
            else Undo.RecordObject(parent, undoName);
            parent.Sources.Clear();
            parent.Sources.Add(new VRCConstraintSource(world, 1f, Vector3.zero, Vector3.zero));
            parent.PositionAtRest = thrown.localPosition;
            parent.RotationAtRest = Vector3.zero;
            parent.GlobalWeight = 0f;
            parent.Locked = true;
            parent.IsActive = true;
            if (PrefabUtility.IsPartOfPrefabInstance(parent)) PrefabUtility.RecordPrefabInstancePropertyModifications(parent);

            Transform spin = SaberOffsetInstaller.Child(thrown, Spin);
            Undo.RecordObject(spin, undoName);
            spin.localPosition = new Vector3(0f, 0f, grip - bladeStart);
            spin.localRotation = Quaternion.identity;
            spin.localScale = Vector3.one;
            var rotation = spin.GetComponent<VRCRotationConstraint>();
            if (rotation == null) rotation = Undo.AddComponent<VRCRotationConstraint>(spin.gameObject);
            else Undo.RecordObject(rotation, undoName);
            rotation.Sources.Clear();
            rotation.Sources.Add(new VRCConstraintSource(thrown, 1f, Vector3.zero, Vector3.zero));
            rotation.RotationAtRest = Vector3.zero;
            rotation.RotationOffset = Vector3.zero;
            rotation.GlobalWeight = 0f;
            rotation.Locked = true;
            rotation.IsActive = true;
            return spin;
        }

        public static Transform BuildContacts(Transform avatarRoot, string undoName)
        {
            Transform holder = SaberOffsetInstaller.Child(avatarRoot, Contacts);
            Undo.RecordObject(holder, undoName);
            holder.localPosition = Vector3.zero;
            holder.localRotation = Quaternion.identity;
            holder.localScale = Vector3.one;
            foreach (VRCContactReceiver old in holder.GetComponents<VRCContactReceiver>()) Undo.DestroyObjectImmediate(old);
            foreach (string part in Parts)
            {
                foreach (bool left in Sides)
                {
                    string name = part + SaberOffsetNames.Hand(left);
                    var receiver = Undo.AddComponent<VRCContactReceiver>(holder.gameObject);
                    receiver.rootTransform = holder;
                    receiver.shapeType = ContactBase.ShapeType.Sphere;
                    receiver.radius = ContactRadius;
                    receiver.position = Vector3.zero;
                    receiver.allowSelf = true;
                    receiver.allowOthers = true;
                    receiver.localOnly = false;
                    receiver.receiverType = ContactReceiver.ReceiverType.Constant;
                    receiver.parameter = ParamPrefix + name;
                    receiver.collisionTags = new List<string> { TagPrefix + name };
#if VSU_TRICKS
                    receiver.advancedParameters = ContactReceiver.AdvancedParameter.SenderLossyScale;
#endif
                }
            }
            return holder;
        }

        public static bool HasNodes(Transform slot)
        {
            Transform spin = slot != null ? slot.parent : null;
            Transform thrown = spin != null ? spin.parent : null;
            if (thrown == null || spin.name != Spin || thrown.name != Throw) return false;
            var parent = thrown.GetComponent<VRCParentConstraint>();
            Transform source = parent != null && parent.Sources.Count > 0 ? parent.Sources[0].SourceTransform : null;
            return source != null && source.name == World && EditorUtility.IsPersistent(source) && spin.GetComponent<VRCRotationConstraint>() != null;
        }

        public static bool HasContacts(Transform avatarRoot)
        {
            Transform holder = avatarRoot.Find(Contacts);
            if (holder == null) return false;
            var tags = new HashSet<string>(holder.GetComponents<VRCContactReceiver>().SelectMany(c => c.collisionTags));
            return tags.SetEquals(Parts.SelectMany(part => Sides.Select(left => TagPrefix + part + SaberOffsetNames.Hand(left))));
        }

        public static Dictionary<string, (AnimatorControllerParameterType type, float def)> FxParameters()
        {
            var result = new Dictionary<string, (AnimatorControllerParameterType, float)>();
            if (!Supported) return result;
            foreach (bool left in Sides)
            {
                foreach (string param in new[] { PosParam(left), RotParam(left) })
                {
                    result[param] = (AnimatorControllerParameterType.Bool, 0f);
                    foreach (string axis in new[] { "X", "Y", "Z" })
                        result[ScaleParam(param, axis)] = (AnimatorControllerParameterType.Float, 1f);
                }
            }
            return result;
        }

        public static List<Motion> PoseMotions(AnimatorController fx, string folder, Transform avatarRoot, Transform spin, bool left)
        {
            Transform thrown = spin.parent;
            string pos = PosParam(left), rot = RotParam(left);
            string side = "Trick " + SaberOffsetNames.Hand(left) + " ";
            var result = new List<Motion>();

            Motion Axis(string label, Transform target, System.Type type, string property, string param, float limit, params (float scale, int sign)[] keys)
            {
                AnimationClip min = ValueClip(folder, side + label + " Min", avatarRoot, (target, type, property, -limit));
                AnimationClip max = ValueClip(folder, side + label + " Max", avatarRoot, (target, type, property, limit));
                return Tree(fx, side + label, param, keys.Select(k => (k.scale, k.sign < 0 ? min : max)).ToArray());
            }

            const float p = PositionLimit / PositionScale;
            const float a = 180f / AngleScale;
            foreach (string axis in new[] { "X", "Y", "Z" })
            {
                string c = axis.ToLowerInvariant();
                result.Add(Axis("Position " + axis, thrown, typeof(VRCParentConstraint), "Sources.source0.ParentPositionOffset." + c,
                    ScaleParam(pos, axis), PositionLimit, (1f - p, -1), (1f + p, 1)));
                var turn = new List<(float, int)> { (1f - a, -1), (1f + a, 1) };
                if (axis == "Z")
                {
                    turn.Add((3f - a, -1));
                    turn.Add((3f + a, 1));
                }
                result.Add(Axis("Rotation " + axis, thrown, typeof(VRCParentConstraint), "Sources.source0.ParentRotationOffset." + c,
                    ScaleParam(rot, axis), 180f, turn.ToArray()));
            }
            result.Add(Axis("Spin", spin, typeof(VRCRotationConstraint), "RotationOffset.x", ScaleParam(rot, "X"), 180f, (1f - a, -1), (1f + a, 1)));
            return result;
        }

        public static void AddLayer(AnimatorController fx, string layerName, string folder, Transform avatarRoot, Transform spin, bool left, bool wd,
            VSUSaberOffsetInstall record)
        {
            Transform thrown = spin.parent;
            string side = "Trick " + SaberOffsetNames.Hand(left) + " ";
            AnimationClip Weights(string label, bool active, float throwWeight, float spinWeight) => ValueClip(folder, side + label, avatarRoot,
                (thrown, typeof(VRCParentConstraint), "IsActive", active ? 1f : 0f),
                (thrown, typeof(VRCParentConstraint), "GlobalWeight", throwWeight),
                (spin, typeof(VRCRotationConstraint), "IsActive", active ? 1f : 0f),
                (spin, typeof(VRCRotationConstraint), "GlobalWeight", spinWeight));

            string pos = PosParam(left), rot = RotParam(left), roll = ScaleParam(rot, "Z");
            AnimationClip ready = Weights("Ready", true, 0f, 0f);
            Motion throwOn = Tree(fx, side + "Throw", ScaleParam(pos, "X"), (0f, ready), (0.1f, Weights("Throw", true, 1f, 0f)));
            Motion spinOn = Tree(fx, side + "Rotate", ScaleParam(rot, "X"), (0f, ready), (0.25f, Weights("Rotate", true, 0f, 1f)));

            AnimatorStateMachine sm = SaberOffsetInstaller.NewLayer(fx, layerName, record);
            AnimatorState hand = SaberOffsetInstaller.AddState(sm, "Hand", Weights("Off", false, 0f, 0f), wd, new Vector3(300, 100));
            AnimatorState readyState = SaberOffsetInstaller.AddState(sm, "Ready", ready, wd, new Vector3(550, 100));
            AnimatorState thrownState = SaberOffsetInstaller.AddState(sm, "Throw", throwOn, wd, new Vector3(800, 0));
            AnimatorState back = SaberOffsetInstaller.AddState(sm, "Way Back", ready, wd, new Vector3(800, 100));
            AnimatorState rotate = SaberOffsetInstaller.AddState(sm, "Rotate", spinOn, wd, new Vector3(800, 200));
            sm.defaultState = hand;

            var hasPos = (AnimatorConditionMode.If, 0f, pos);
            var noPos = (AnimatorConditionMode.IfNot, 0f, pos);
            var hasRot = (AnimatorConditionMode.If, 0f, rot);
            var noRot = (AnimatorConditionMode.IfNot, 0f, rot);
            var flying = (AnimatorConditionMode.Less, 2f, roll);
            var landing = (AnimatorConditionMode.Greater, 2f, roll);

            foreach (AnimatorState s in new[] { thrownState, back })
            {
                SaberOffsetInstaller.Transition(s, readyState, noPos);
                SaberOffsetInstaller.Transition(s, readyState, noRot);
            }
            SaberOffsetInstaller.Transition(hand, readyState, hasRot);
            Fade(readyState, thrownState, ThrowTime, hasPos, hasRot, flying);
            Fade(thrownState, back, ReturnTime, landing);
            Fade(back, thrownState, ThrowTime, hasPos, hasRot, flying);
            SaberOffsetInstaller.Transition(readyState, rotate, noPos, hasRot);
            SaberOffsetInstaller.Transition(rotate, readyState, noRot);
            SaberOffsetInstaller.Transition(rotate, readyState, hasPos);
            AnimatorStateTransition settle = SaberOffsetInstaller.Transition(readyState, hand, noRot);
            settle.hasExitTime = true;
            settle.exitTime = SettleTime / ready.length;
        }

        private static void Fade(AnimatorState from, AnimatorState to, float seconds, params (AnimatorConditionMode, float, string)[] conditions)
        {
            AnimatorStateTransition t = SaberOffsetInstaller.Transition(from, to, conditions);
            t.duration = seconds;
            t.interruptionSource = TransitionInterruptionSource.Destination;
        }

        private static BlendTree Tree(AnimatorController fx, string name, string param, params (float threshold, AnimationClip clip)[] children)
        {
            BlendTree tree = SaberOffsetInstaller.NewTree(fx, name, BlendTreeType.Simple1D, param);
            tree.useAutomaticThresholds = false;
            tree.children = children.Select(c => new ChildMotion { motion = c.clip, threshold = c.threshold, timeScale = 1f }).ToArray();
            return tree;
        }

        private static AnimationClip ValueClip(string folder, string name, Transform avatarRoot,
            params (Transform target, System.Type type, string property, float value)[] values) =>
            SaberOffsetInstaller.Clip(folder, name, clip =>
            {
                foreach (var v in values)
                    SaberOffsetInstaller.SetConstant(clip,
                        EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(v.target, avatarRoot), v.type, v.property), v.value);
            });
    }
}
