using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDKBase;
using ExpressionParameter = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter;
using ExpressionValueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType;
using Object = UnityEngine.Object;

namespace VSU.SaberOffset.Editor
{
    [Serializable]
    public class SaberOffsetOptions
    {
        public bool simple = true;
        public bool advanced = true;
        public Transform leftHand;
        public Transform rightHand;
        public Transform leftSaber;
        public Transform rightSaber;
        public float bladeStart = 0.08f;
        public float bladeLength = 1.0f;
        public VRCExpressionsMenu targetMenu;

        public bool PerHand => advanced;
        public bool AnyMode => simple || advanced;
    }

    public class SaberOffsetReport
    {
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public readonly List<string> notes = new List<string>();
        public bool removed;
        public bool Ok => errors.Count == 0;
    }

    public struct SaberOffsetCost
    {
        public int existingBits;
        public int addedBits;
        public int addedSynced;
        public int addedLocal;
        public int TotalBits => existingBits + addedBits;
        public bool Fits => TotalBits <= VRCExpressionParameters.MAX_PARAMETER_COST;
    }

    public static class SaberOffsetInstaller
    {
        private const string ApplyName = "Apply VSU Saber Offset";
        private const string RemoveName = "Remove VSU Saber Offset";
        private const string UnpackAvatarWarning = "Apply will unpack your avatar's prefab in this scene so your sabers can move.";
        private const string UnpackSaberWarning = "Apply will unpack your saber prefab in this scene so your sabers can move.";
        private const string OlderWarning = "This avatar still has an older setup, so press Apply and upload it again.";
        private static readonly SaberAxis[] Axes = (SaberAxis[])Enum.GetValues(typeof(SaberAxis));

        public static VSUSaberOffsetInstall FindInstall(VRCAvatarDescriptor avatar) =>
            avatar == null ? null : avatar.GetComponent<VSUSaberOffsetInstall>();

        public static bool IsInstalled(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return false;
            if (FindInstall(avatar) != null) return true;
            if (FindOwnObjects(avatar).Count > 0) return true;
            AnimatorController fx = GetFx(avatar);
            if (fx != null && fx.layers.Any(l => IsOwnLayer(l.name))) return true;
            VRCExpressionParameters ps = avatar.customExpressions ? avatar.expressionParameters : null;
            return ps != null && ps.parameters != null && ps.parameters.Any(p => p != null && IsOwnParam(p.name));
        }

        public static void ReadSettings(VSUSaberOffsetInstall record, SaberOffsetOptions o)
        {
            if (record == null) return;
            o.simple = record.simple;
            o.advanced = record.perHand;
            o.bladeStart = record.bladeStart;
            o.bladeLength = record.bladeLength;
            o.targetMenu = record.menu as VRCExpressionsMenu;
        }

        public static List<ExpressionParameter> PlannedParameters(SaberOffsetOptions o)
        {
            var list = new List<ExpressionParameter>();
            if (!o.AnyMode) return list;
            foreach (bool left in Hands(o.PerHand))
                foreach (SaberAxis a in Axes)
                    list.Add(NewParam(SaberOffsetNames.Live(a, left, o.PerHand), ExpressionValueType.Float, 0.5f, false, true));
            list.Add(NewParam(SaberOffsetNames.SabersParam, ExpressionValueType.Bool, 1f, true, true));
            list.Add(NewParam(SaberOffsetNames.SlotParam, ExpressionValueType.Int, 0f, true, false));
            if (o.simple)
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++)
                    foreach (SaberAxis a in Axes)
                        list.Add(NewParam(SaberOffsetNames.Simple(s, a), ExpressionValueType.Float, 0.5f, true, false));
            if (o.advanced)
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++)
                    foreach (bool left in new[] { true, false })
                        foreach (SaberAxis a in Axes)
                            list.Add(NewParam(SaberOffsetNames.Advanced(s, a, left), ExpressionValueType.Float, 0.5f, true, false));
            return list;
        }

        public static SaberOffsetCost ComputeCost(VRCAvatarDescriptor avatar, SaberOffsetOptions o)
        {
            var cost = new SaberOffsetCost();
            VRCExpressionParameters ps = avatar != null && avatar.customExpressions ? avatar.expressionParameters : null;
            if (ps != null && ps.parameters != null)
                cost.existingBits = SyncedBits(ps.parameters.Where(p => p != null && !string.IsNullOrEmpty(p.name) && !IsOwnParam(p.name)));
            List<ExpressionParameter> planned = PlannedParameters(o);
            cost.addedBits = SyncedBits(planned);
            cost.addedSynced = planned.Count(p => p.networkSynced);
            cost.addedLocal = planned.Count - cost.addedSynced;
            return cost;
        }

        public static int SyncedBits(IEnumerable<ExpressionParameter> parameters)
        {
            var probe = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            try
            {
                probe.hideFlags = HideFlags.HideAndDontSave;
                probe.parameters = parameters.Where(p => p != null).ToArray();
                return probe.CalcTotalCost();
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }

        public static SaberOffsetReport Check(VRCAvatarDescriptor avatar, SaberOffsetOptions o)
        {
            var r = new SaberOffsetReport();
            if (avatar == null)
            {
                r.errors.Add("Pick an avatar from the open scene.");
                return r;
            }
            if (EditorUtility.IsPersistent(avatar))
            {
                r.errors.Add("Drag your avatar into the scene and pick that one instead of the prefab file.");
                return r;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                r.errors.Add("Exit Play Mode to apply.");
                return r;
            }
            if (!o.AnyMode)
            {
                if (!IsInstalled(avatar)) r.errors.Add("Turn on Simple, Advanced or both.");
                else AddUnpackWarning(r, avatar, FindOwnObjects(avatar));
                return r;
            }

            Transform root = avatar.transform;
            if (o.leftHand == null || o.rightHand == null) r.errors.Add("Pick both hand bones or use an avatar with a humanoid rig.");
            else
            {
                if (o.leftHand == o.rightHand) r.errors.Add("Left and right hand are the same bone.");
                if (!o.leftHand.IsChildOf(root) || !o.rightHand.IsChildOf(root)) r.errors.Add("Pick hand bones from this avatar.");
                if (IsOwnTransform(avatar, o.leftHand) || IsOwnTransform(avatar, o.rightHand)) r.errors.Add("Pick your avatar's hand bones, not parts of the saber setup.");
            }
            if (HasOlderSetup(avatar)) r.warnings.Add(OlderWarning);
            CheckSabers(r, CheckSaber(avatar, o.leftSaber, o.leftHand, true), CheckSaber(avatar, o.rightSaber, o.rightHand, false));
            if (o.leftSaber != null && o.leftSaber == o.rightSaber) r.errors.Add("Left and right saber are the same object.");
            if (o.bladeLength <= 0f) r.errors.Add("Blade length has to be above 0.");
            if (o.bladeStart < 0f) r.errors.Add("Blade start can't be negative.");

            SaberOffsetCost cost = ComputeCost(avatar, o);
            if (!cost.Fits)
                r.errors.Add($"Your avatar would use {cost.TotalBits} of {VRCExpressionParameters.MAX_PARAMETER_COST} synced bits, " +
                             "so turn off Advanced or free some parameters.");

            AnimatorController fx = GetFx(avatar);
            if (fx != null)
            {
                foreach (AnimatorControllerParameter p in fx.parameters)
                    if (p.name == SaberOffsetNames.IsLocal && p.type != AnimatorControllerParameterType.Bool)
                        r.errors.Add("Your FX controller has a parameter \"IsLocal\" that isn't a Bool.");
                if (!AssetDatabase.IsOpenForEdit(fx)) r.errors.Add("Your FX controller is read-only.");
                else if (IsInPackage(fx)) r.warnings.Add("Your FX controller is inside a package, so your changes get lost when that package updates.");
            }

            VRCExpressionsMenu menu = o.targetMenu != null ? o.targetMenu : (avatar.customExpressions ? avatar.expressionsMenu : null);
            if (menu != null)
            {
                bool hasEntry = menu.controls != null && menu.controls.Any(c => IsOwnEntry(c, FindInstall(avatar)));
                if (!hasEntry && menu.controls != null && menu.controls.Count >= VRCExpressionsMenu.MAX_CONTROLS)
                    r.errors.Add($"Your menu \"{menu.name}\" is full, so pick one with a free slot.");
                if (EditorUtility.IsPersistent(menu) && IsInPackage(menu))
                    r.errors.Add($"Your menu \"{menu.name}\" is inside a package, so pick one from your Assets folder.");
            }
            if (avatar.customExpressions && avatar.expressionParameters != null && IsInPackage(avatar.expressionParameters))
                r.errors.Add("Your expression parameters are inside a package and can't be changed.");

            if (!AddUnpackWarning(r, avatar, ObjectsToMove(avatar, o)) && PrefabUtility.IsPartOfPrefabInstance(avatar.gameObject) && !IsInstalled(avatar))
                r.notes.Add("Your avatar is a prefab instance.");
            return r;
        }

        [Flags]
        private enum SaberProblem
        {
            None = 0,
            Missing = 1,
            OtherAvatar = 2,
            HoldsHand = 4,
            OwnSetup = 8,
            Constraint = 16,
            Bones = 32
        }

        private static SaberProblem CheckSaber(VRCAvatarDescriptor avatar, Transform saber, Transform hand, bool left)
        {
            if (saber == null) return HasModel(avatar, left) ? SaberProblem.None : SaberProblem.Missing;
            Transform root = avatar.transform;
            if (!saber.IsChildOf(root) || saber == root) return SaberProblem.OtherAvatar;
            if (hand != null && hand.IsChildOf(saber)) return SaberProblem.HoldsHand;
            if (IsOwnTransform(avatar, saber) && saber.parent != null && saber.parent.name != SaberOffsetNames.SaberSlot) return SaberProblem.OwnSetup;
            Transform slot = FindSlot(avatar, left);
            Transform moving = slot != null && saber.IsChildOf(slot) ? slot : saber;
            return (HasOutsideConstraint(saber, moving) ? SaberProblem.Constraint : SaberProblem.None) |
                   (HasOutsideBones(saber, moving) ? SaberProblem.Bones : SaberProblem.None);
        }

        private static void CheckSabers(SaberOffsetReport r, SaberProblem left, SaberProblem right)
        {
            void Add(List<string> list, SaberProblem problem, string one, string both) =>
                AddSides(list, left.HasFlag(problem), right.HasFlag(problem), one, both);

            Add(r.errors, SaberProblem.OtherAvatar, "Your {0} saber has to be inside this avatar.", "Your sabers have to be inside this avatar.");
            Add(r.errors, SaberProblem.HoldsHand, "Your {0} saber contains the hand bone, so pick just the saber model.",
                "Your sabers contain the hand bones, so pick just the saber models.");
            Add(r.errors, SaberProblem.OwnSetup, "This {0} saber is part of the saber setup, so pick your own saber model.",
                "These sabers are part of the saber setup, so pick your own saber models.");
            Add(r.warnings, SaberProblem.Missing, "Pick your {0} saber, or it won't follow your offsets or Trick Saber movement.",
                "Pick your sabers, or they won't follow your offsets or Trick Saber movement.");
            Add(r.warnings, SaberProblem.Constraint, "Remove the constraint on your {0} saber, or it won't follow your offsets or Trick Saber movement.",
                "Remove the constraints on your sabers, or they won't follow your offsets or Trick Saber movement.");
            Add(r.warnings, SaberProblem.Bones, "Pick an object that also contains your {0} saber's bones, or it won't follow your offsets or Trick Saber movement.",
                "Pick objects that also contain your sabers' bones, or they won't follow your offsets or Trick Saber movement.");
        }

        private static void AddSides(List<string> list, bool left, bool right, string one, string both)
        {
            if (left && right) list.Add(both);
            else if (left || right) list.Add(string.Format(one, left ? "left" : "right"));
        }

        public static bool HasOlderSetup(VRCAvatarDescriptor avatar)
        {
            if (avatar == null || !SaberTricks.Supported) return false;
            Transform left = FindSlot(avatar, true), right = FindSlot(avatar, false);
            if (left == null && right == null) return false;
            return !SaberTricks.HasNodes(left) || !SaberTricks.HasNodes(right) || !SaberTricks.HasContacts(avatar.transform);
        }

        private static bool HasModel(VRCAvatarDescriptor avatar, bool left)
        {
            Transform slot = FindSlot(avatar, left);
            return slot != null && slot.childCount > 0;
        }

        private static bool HasOutsideBones(Transform saber, Transform moving) =>
            saber.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s => s.bones.Any(b => b != null && !b.IsChildOf(moving)));

        private static bool HasOutsideConstraint(Transform saber, Transform moving)
        {
            bool Outside(Transform source) => source != null && !source.IsChildOf(moving);
            bool HoldsMesh(Transform t) => t.IsChildOf(saber) &&
                (t.GetComponentInChildren<MeshRenderer>(true) != null || t.GetComponentInChildren<SkinnedMeshRenderer>(true) != null);

            foreach (IConstraint c in saber.GetComponentsInChildren<IConstraint>(true))
            {
                if (c is ScaleConstraint || !c.constraintActive || !HoldsMesh(((Component)c).transform)) continue;
                for (int i = 0; i < c.sourceCount; i++)
                    if (Outside(c.GetSource(i).sourceTransform)) return true;
            }
            foreach (VRCConstraintBase c in saber.GetComponentsInChildren<VRCConstraintBase>(true))
            {
                if (c is VRCScaleConstraint || !c.IsActive || !HoldsMesh(c.TargetTransform != null ? c.TargetTransform : c.transform)) continue;
                for (int i = 0; i < c.Sources.Count; i++)
                    if (Outside(c.Sources[i].SourceTransform)) return true;
            }
            return false;
        }

        private static List<Transform> ObjectsToMove(VRCAvatarDescriptor avatar, SaberOffsetOptions o)
        {
            var list = new List<Transform>();
            foreach (bool left in new[] { true, false })
            {
                Transform hand = left ? o.leftHand : o.rightHand;
                Transform saber = left ? o.leftSaber : o.rightSaber;
                Transform root = FindRoot(avatar, left);
                Transform slot = FindSlot(avatar, left);
                if (root != null && root.parent != hand) list.Add(root);
                if (SaberTricks.Supported && slot != null && slot.parent.name != SaberTricks.Spin) list.Add(slot);
                if (saber != null && (slot == null || !saber.IsChildOf(slot))) list.Add(saber);
            }
            return list;
        }

        private static GameObject PrefabOwner(Transform t)
        {
            GameObject owner = PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
            return owner == t.gameObject ? null : owner;
        }

        private static bool AddUnpackWarning(SaberOffsetReport r, VRCAvatarDescriptor avatar, List<Transform> objects)
        {
            List<GameObject> owners = objects.Select(PrefabOwner).Where(owner => owner != null).ToList();
            if (owners.Count == 0) return false;
            r.warnings.Add(owners.Any(owner => avatar.transform.IsChildOf(owner.transform)) ? UnpackAvatarWarning : UnpackSaberWarning);
            return true;
        }

        private static void Unpack(Transform t)
        {
            for (GameObject owner = PrefabOwner(t); owner != null; owner = PrefabOwner(t))
                PrefabUtility.UnpackPrefabInstance(owner, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
        }

        private static void Move(Transform t, Transform parent, bool keepWorldPose, string undoName)
        {
            Undo.SetTransformParent(t, parent, keepWorldPose, undoName);
            if (t.parent != parent) throw new InvalidOperationException($"Unity couldn't move \"{t.name}\".");
        }

        public static SaberOffsetReport Apply(VRCAvatarDescriptor avatar, SaberOffsetOptions o)
        {
            SaberOffsetReport r = Check(avatar, o);
            if (!r.Ok) return r;
            if (!o.AnyMode) return Remove(avatar);

            bool update = IsInstalled(avatar);
            List<string> checkWarnings = r.warnings.ToList();
            List<Transform> toMove = ObjectsToMove(avatar, o);
            bool unpack = toMove.Any(t => PrefabOwner(t) != null);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(ApplyName);
            try
            {
                foreach (Transform t in toMove) Unpack(t);

                VSUSaberOffsetInstall record = FindInstall(avatar);
                if (record == null) record = Undo.AddComponent<VSUSaberOffsetInstall>(avatar.gameObject);
                else Undo.RecordObject(record, ApplyName);

                string folder = record.generatedFolder;
                if (string.IsNullOrEmpty(folder) || !folder.StartsWith(SaberOffsetNames.GeneratedRoot + "/", StringComparison.Ordinal) ||
                    !AssetDatabase.IsValidFolder(folder))
                    folder = CreateGeneratedFolder(avatar.gameObject.name);
                EnsureFolder(folder + "/Clips");
                EnsureFolder(folder + "/Menus");

                record.version = SaberOffsetNames.Version;
                record.generatedFolder = folder;
                record.simple = o.simple;
                record.perHand = o.PerHand;
                record.bladeStart = o.bladeStart;
                record.bladeLength = o.bladeLength;

                Animator animator = avatar.GetComponent<Animator>();
                List<Transform> own = FindOwnObjects(avatar);
                Transform oldLeft = record.leftRoot != null ? record.leftRoot : own.FirstOrDefault(t => t.name == SaberOffsetNames.RootLeft);
                Transform oldRight = record.rightRoot != null ? record.rightRoot : own.FirstOrDefault(t => t.name == SaberOffsetNames.RootRight);
                Transform leftOffset, rightOffset, leftScale, rightScale, leftSlot, rightSlot, leftSpin, rightSpin;
                Transform world = SaberTricks.Supported ? SaberTricks.WorldAnchor(folder) : null;
                record.leftRoot = BuildHand(avatar.transform, animator, o.leftHand, true, o, oldLeft, world, out leftOffset, out leftScale, out leftSlot, out leftSpin, out record.leftMarker, out SaberRig.Rest leftRest);
                record.rightRoot = BuildHand(avatar.transform, animator, o.rightHand, false, o, oldRight, world, out rightOffset, out rightScale, out rightSlot, out rightSpin, out record.rightMarker, out SaberRig.Rest rightRest);
                AddSides(r.warnings, leftRest.nonUniformScale, rightRest.nonUniformScale, "Your {0} hand bone is scaled unevenly, so the saber may look stretched.",
                    "Your hand bones are scaled unevenly, so your sabers may look stretched.");
                AddSides(r.warnings, !leftRest.fromHumanoidTPose, !rightRest.fromHumanoidTPose,
                    "Your {0} saber's rest pose comes from the current pose, since there's no humanoid T-pose.",
                    "Your sabers' rest pose comes from the current pose, since there's no humanoid T-pose.");
                if (SaberTricks.Supported) SaberTricks.BuildContacts(avatar.transform, ApplyName);

                AnimatorController fx = EnsureFx(avatar, folder, record, r);
                RemoveOwnLayers(fx, ApplyName);
                record.fxLayers.Clear();
                bool writeDefaults = DetectWriteDefaults(fx);
                AnimationClip empty = Clip(folder, "Empty", c => { });
                var poseClips = new Dictionary<(SaberAxis, bool), AnimationClip[]>();
                foreach (bool left in new[] { true, false })
                {
                    Transform offset = left ? leftOffset : rightOffset;
                    Transform scale = left ? leftScale : rightScale;
                    foreach (SaberAxis a in Axes)
                        poseClips[(a, left)] = AxisClips(folder, avatar.transform, offset, scale, a, left);
                }
                AnimationClip sabersOn = VisibilityClip(folder, "Sabers On", avatar.transform, leftSlot, rightSlot, true);
                AnimationClip sabersOff = VisibilityClip(folder, "Sabers Off", avatar.transform, leftSlot, rightSlot, false);
                SyncFxParameters(fx, o, record);
                AddSlotLayer(fx, o, empty, writeDefaults, record);
                var trickPoses = new List<Motion>();
                if (SaberTricks.Supported)
                    foreach (bool left in new[] { true, false })
                        trickPoses.AddRange(SaberTricks.PoseMotions(fx, folder, avatar.transform, left ? leftSpin : rightSpin, left));
                AddPoseLayer(fx, o, poseClips, trickPoses, record);
                AddSabersLayer(fx, sabersOn, sabersOff, writeDefaults, record);
                if (SaberTricks.Supported)
                    foreach (bool left in new[] { true, false })
                        SaberTricks.AddLayer(fx, left ? SaberOffsetNames.LayerTrickLeft : SaberOffsetNames.LayerTrickRight, folder, avatar.transform,
                            left ? leftSpin : rightSpin, left, writeDefaults, record);

                var pending = new List<(Object asset, string path)>();
                SyncExpressionParameters(avatar, folder, o, record, r, pending);
                SyncMenu(avatar, folder, o, record);
                foreach (var (asset, path) in pending) AssetDatabase.CreateAsset(asset, path);

                Undo.IncrementCurrentGroup();
                MoveSaber(o.leftSaber, leftSlot, record);
                MoveSaber(o.rightSaber, rightSlot, record);

                EditorUtility.SetDirty(record);
                AssetDatabase.SaveAssets();

                r.warnings.RemoveAll(checkWarnings.Contains);
                string applied = update ? "Applied again" : "Applied";
                r.notes.Add(unpack ? applied + ", and your prefab is now unpacked in this scene." : applied + ".");
                if (!SaberTricks.Supported)
                    r.notes.Add("Update the VRChat SDK to 3.10.6 or newer and apply again so your sabers follow Trick Saber movement.");
                if (!writeDefaults) r.notes.Add("Your FX controller uses Write Defaults off, so the new states do too.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                r.errors.Add("Apply failed and everything was undone: " + e.Message);
                Undo.CollapseUndoOperations(group);
                Undo.RevertAllDownToGroup(group);
                return r;
            }
            Undo.CollapseUndoOperations(group);
            return r;
        }

        private static Transform BuildHand(Transform avatarRoot, Animator animator, Transform hand, bool left, SaberOffsetOptions o,
            Transform existing, Transform world, out Transform offset, out Transform scale, out Transform slot, out Transform spin,
            out Transform marker, out SaberRig.Rest rest)
        {
            rest = SaberRig.ComputeRest(avatarRoot, animator, hand, left);

            Transform root = existing;
            if (root == null)
            {
                var go = new GameObject(left ? SaberOffsetNames.RootLeft : SaberOffsetNames.RootRight);
                Undo.RegisterCreatedObjectUndo(go, ApplyName);
                root = go.transform;
                root.SetParent(hand, false);
            }
            else
            {
                if (root.parent != hand) Move(root, hand, false, ApplyName);
                Undo.RecordObject(root, ApplyName);
            }
            root.localPosition = rest.localPosition;
            root.localRotation = rest.localRotation;
            root.localScale = rest.localScale;

            offset = Child(root, SaberOffsetNames.Offset);
            var constraint = offset.GetComponent<VRCParentConstraint>();
            if (constraint == null) constraint = Undo.AddComponent<VRCParentConstraint>(offset.gameObject);
            else Undo.RecordObject(constraint, ApplyName);
            constraint.Sources.Clear();
            constraint.Sources.Add(new VRCConstraintSource(root, 1f, Vector3.zero, Vector3.zero));
            constraint.IsActive = true;
            constraint.Locked = true;

            scale = Child(offset, SaberOffsetNames.Scale);
            slot = FindDeep(scale, SaberOffsetNames.SaberSlot);
            if (slot == null) slot = Child(scale, SaberOffsetNames.SaberSlot);
            marker = Child(scale, left ? SaberOffsetNames.MarkerLeft : SaberOffsetNames.MarkerRight);

            Undo.RecordObject(scale, ApplyName);
            scale.localPosition = Vector3.zero;
            scale.localRotation = Quaternion.identity;
            scale.localScale = Vector3.one;
            Undo.RecordObject(marker, ApplyName);
            marker.localPosition = new Vector3(0f, 0f, o.bladeStart);
            marker.localRotation = Quaternion.identity;
            marker.localScale = new Vector3(1f, 1f, o.bladeLength);

            spin = null;
            if (SaberTricks.Supported)
            {
                spin = SaberTricks.BuildNodes(world, scale, o.bladeStart, 0f, ApplyName);
                if (slot.parent != spin) Move(slot, spin, false, ApplyName);
            }

            var sender = marker.GetComponent<VRCContactSender>();
            if (sender == null) sender = Undo.AddComponent<VRCContactSender>(marker.gameObject);
            else Undo.RecordObject(sender, ApplyName);
            sender.rootTransform = marker;
            sender.shapeType = ContactBase.ShapeType.Sphere;
            sender.radius = SaberOffsetNames.MarkerRadius;
            sender.position = Vector3.zero;
            sender.localOnly = true;
            sender.collisionTags = new List<string> { left ? SaberOffsetNames.TagLeft : SaberOffsetNames.TagRight, SaberOffsetNames.TagMatch, SaberOffsetNames.TagLength };
            return root;
        }

        internal static Transform Child(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, ApplyName);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void MoveSaber(Transform saber, Transform slot, VSUSaberOffsetInstall record)
        {
            if (saber == null || saber.IsChildOf(slot)) return;
            Undo.RecordObject(record, ApplyName);
            var moved = new VSUSaberOffsetInstall.MovedObject
            {
                target = saber,
                originalParent = saber.parent,
                originalSiblingIndex = saber.GetSiblingIndex(),
                activated = !saber.gameObject.activeSelf
            };
            record.movedObjects.RemoveAll(m => m == null || m.target == null || m.target == saber);
            record.movedObjects.Add(moved);
            Move(saber, slot, true, ApplyName);
            if (moved.activated)
            {
                Undo.RecordObject(saber.gameObject, ApplyName);
                saber.gameObject.SetActive(true);
            }
        }

        private static int FxLayerIndex(VRCAvatarDescriptor avatar)
        {
            if (avatar.baseAnimationLayers == null) return -1;
            for (int i = 0; i < avatar.baseAnimationLayers.Length; i++)
                if (avatar.baseAnimationLayers[i].type == VRCAvatarDescriptor.AnimLayerType.FX) return i;
            return -1;
        }

        public static AnimatorController GetFx(VRCAvatarDescriptor avatar)
        {
            if (avatar == null || !avatar.customizeAnimationLayers) return null;
            int i = FxLayerIndex(avatar);
            if (i < 0 || avatar.baseAnimationLayers[i].isDefault) return null;
            var fx = avatar.baseAnimationLayers[i].animatorController as AnimatorController;
            return fx != null && EditorUtility.IsPersistent(fx) ? fx : null;
        }

        private static AnimatorController EnsureFx(VRCAvatarDescriptor avatar, string folder, VSUSaberOffsetInstall record, SaberOffsetReport r)
        {
            AnimatorController fx = GetFx(avatar);
            if (fx != null)
            {
                if (record.fxController != fx) record.fxController = fx;
                return fx;
            }

            Undo.RecordObject(avatar, ApplyName);
            if (!avatar.customizeAnimationLayers)
            {
                record.enabledCustomLayers = true;
                avatar.customizeAnimationLayers = true;
            }
            if (FxLayerIndex(avatar) < 0)
            {
                var before = new HashSet<VRCAvatarDescriptor.AnimLayerType>((avatar.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]).Select(l => l.type));
                avatar.baseAnimationLayers = DefaultLayers(avatar.baseAnimationLayers);
                foreach (var l in avatar.baseAnimationLayers)
                    if (!before.Contains(l.type)) record.addedLayerTypes.Add((int)l.type);
            }
            int i = FxLayerIndex(avatar);

            string path = folder + "/FX.controller";
            fx = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (fx == null) fx = AnimatorController.CreateAnimatorControllerAtPath(path);
            avatar.baseAnimationLayers[i].isDefault = false;
            avatar.baseAnimationLayers[i].isEnabled = true;
            avatar.baseAnimationLayers[i].animatorController = fx;
            record.fxController = fx;
            record.createdFxController = true;
            EditorUtility.SetDirty(avatar);
            r.notes.Add("Made a new FX controller in " + folder + " because your avatar had none.");
            return fx;
        }

        private static VRCAvatarDescriptor.CustomAnimLayer[] DefaultLayers(VRCAvatarDescriptor.CustomAnimLayer[] existing)
        {
            var types = new[]
            {
                VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive,
                VRCAvatarDescriptor.AnimLayerType.Gesture, VRCAvatarDescriptor.AnimLayerType.Action,
                VRCAvatarDescriptor.AnimLayerType.FX
            };
            var list = new List<VRCAvatarDescriptor.CustomAnimLayer>(existing ?? new VRCAvatarDescriptor.CustomAnimLayer[0]);
            foreach (var t in types)
                if (!list.Any(l => l.type == t))
                    list.Add(new VRCAvatarDescriptor.CustomAnimLayer { type = t, isDefault = true, isEnabled = true });
            return list.ToArray();
        }

        private static bool DetectWriteDefaults(AnimatorController fx)
        {
            int on = 0, off = 0;
            foreach (AnimatorControllerLayer l in fx.layers)
                if (!IsOwnLayer(l.name)) CountWd(l.stateMachine, ref on, ref off);
            return !(off > 0 && on == 0);
        }

        private static void CountWd(AnimatorStateMachine sm, ref int on, ref int off)
        {
            if (sm == null) return;
            foreach (ChildAnimatorState s in sm.states)
            {
                if (s.state.writeDefaultValues) on++;
                else off++;
            }
            foreach (ChildAnimatorStateMachine c in sm.stateMachines) CountWd(c.stateMachine, ref on, ref off);
        }

        private static void RemoveOwnLayers(AnimatorController fx, string undoName)
        {
            string fxPath = AssetDatabase.GetAssetPath(fx);
            var subAssets = new HashSet<Object>();
            foreach (AnimatorControllerLayer l in fx.layers)
                if (IsOwnLayer(l.name))
                    CollectSubAssets(l.stateMachine, fxPath, subAssets);
            if (!fx.layers.Any(l => IsOwnLayer(l.name))) return;
            Undo.RecordObject(fx, undoName);
            for (int i = fx.layers.Length - 1; i >= 0; i--)
                if (IsOwnLayer(fx.layers[i].name))
                    fx.RemoveLayer(i);
            foreach (Object o in subAssets)
                if (o != null) Undo.DestroyObjectImmediate(o);
            EditorUtility.SetDirty(fx);
        }

        private static void SyncFxParameters(AnimatorController fx, SaberOffsetOptions o, VSUSaberOffsetInstall record)
        {
            var wanted = new Dictionary<string, (AnimatorControllerParameterType type, float def)>
            {
                [SaberOffsetNames.OneParam] = (AnimatorControllerParameterType.Float, 1f)
            };
            foreach (ExpressionParameter p in PlannedParameters(o))
            {
                AnimatorControllerParameterType type = p.valueType == ExpressionValueType.Int ? AnimatorControllerParameterType.Int
                    : p.valueType == ExpressionValueType.Bool ? AnimatorControllerParameterType.Bool
                    : AnimatorControllerParameterType.Float;
                wanted[p.name] = (type, p.defaultValue);
            }
            foreach (var p in SaberTricks.FxParameters()) wanted[p.Key] = p.Value;

            Undo.RecordObject(fx, ApplyName);
            AnimatorControllerParameter[] current = fx.parameters;
            var kept = new List<AnimatorControllerParameter>();
            foreach (AnimatorControllerParameter p in current)
            {
                if (IsOwnParam(p.name) && (!wanted.TryGetValue(p.name, out var w) || w.type != p.type)) continue;
                kept.Add(p);
            }
            var names = new HashSet<string>(kept.Select(p => p.name));
            if (!names.Contains(SaberOffsetNames.IsLocal))
            {
                kept.Add(NewFxParam(SaberOffsetNames.IsLocal, AnimatorControllerParameterType.Bool, 0f));
                names.Add(SaberOffsetNames.IsLocal);
                if (!record.fxParameters.Contains(SaberOffsetNames.IsLocal)) record.fxParameters.Add(SaberOffsetNames.IsLocal);
            }
            foreach (var kv in wanted)
                if (!names.Contains(kv.Key))
                    kept.Add(NewFxParam(kv.Key, kv.Value.type, kv.Value.def));
            fx.parameters = kept.ToArray();
            record.fxParameters.RemoveAll(n => n != SaberOffsetNames.IsLocal);
            record.fxParameters.AddRange(wanted.Keys);
            EditorUtility.SetDirty(fx);
        }

        private static AnimatorControllerParameter NewFxParam(string name, AnimatorControllerParameterType type, float def) =>
            new AnimatorControllerParameter
            {
                name = name,
                type = type,
                defaultFloat = def,
                defaultInt = (int)def,
                defaultBool = def > 0.5f
            };

        private static void AddSlotLayer(AnimatorController fx, SaberOffsetOptions o, AnimationClip empty, bool wd, VSUSaberOffsetInstall record)
        {
            AnimatorStateMachine sm = NewLayer(fx, SaberOffsetNames.LayerSlots, record);
            AnimatorState remote = AddState(sm, "Remote", empty, wd, new Vector3(30, 150));
            AnimatorState hub = AddState(sm, "Local", empty, wd, new Vector3(30, 250));
            sm.defaultState = remote;
            Transition(remote, hub, (AnimatorConditionMode.If, 0, SaberOffsetNames.IsLocal));

            var modes = new List<bool>();
            if (o.simple) modes.Add(false);
            if (o.advanced) modes.Add(true);
            var values = new List<int>();
            foreach (bool advanced in modes)
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++)
                    values.Add(SaberOffsetNames.SlotValue(advanced, s));

            AnimatorState off = AddState(sm, "Off", empty, wd, new Vector3(300, 250));
            Driver(off, d =>
            {
                foreach (bool left in Hands(o.PerHand))
                    foreach (SaberAxis a in Axes)
                        d.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                        {
                            type = VRC_AvatarParameterDriver.ChangeType.Set,
                            name = SaberOffsetNames.Live(a, left, o.PerHand),
                            value = 0.5f
                        });
            });
            Transition(hub, off, values.Select(v => (AnimatorConditionMode.NotEqual, (float)v, SaberOffsetNames.SlotParam)).ToArray());
            foreach (int v in values)
                Transition(off, hub, (AnimatorConditionMode.Equals, v, SaberOffsetNames.SlotParam));

            int row = 0;
            foreach (bool advanced in modes)
            {
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++, row++)
                {
                    int value = SaberOffsetNames.SlotValue(advanced, s);
                    string label = (advanced ? "Advanced " : "Simple ") + s;
                    AnimatorState a = AddState(sm, label + " A", empty, wd, new Vector3(550, 350 + 100 * row));
                    AnimatorState b = AddState(sm, label + " B", empty, wd, new Vector3(800, 350 + 100 * row));
                    foreach (AnimatorState st in new[] { a, b })
                    {
                        int slot = s;
                        Driver(st, d =>
                        {
                            foreach (bool left in Hands(o.PerHand))
                                foreach (SaberAxis ax in Axes)
                                    d.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                                    {
                                        type = VRC_AvatarParameterDriver.ChangeType.Copy,
                                        name = SaberOffsetNames.Live(ax, left, o.PerHand),
                                        source = advanced ? SaberOffsetNames.Advanced(slot, ax, left) : SaberOffsetNames.Simple(slot, ax)
                                    });
                        });
                    }
                    Transition(hub, a, (AnimatorConditionMode.Equals, value, SaberOffsetNames.SlotParam));
                    Transition(a, hub, (AnimatorConditionMode.NotEqual, value, SaberOffsetNames.SlotParam));
                    Transition(a, b, (AnimatorConditionMode.Equals, value, SaberOffsetNames.SlotParam));
                    Transition(b, hub, (AnimatorConditionMode.NotEqual, value, SaberOffsetNames.SlotParam));
                    Transition(b, a, (AnimatorConditionMode.Equals, value, SaberOffsetNames.SlotParam));
                }
            }
        }

        private static void AddPoseLayer(AnimatorController fx, SaberOffsetOptions o, Dictionary<(SaberAxis, bool), AnimationClip[]> clips,
            List<Motion> extra, VSUSaberOffsetInstall record)
        {
            AnimatorStateMachine sm = NewLayer(fx, SaberOffsetNames.LayerPose, record);
            var tree = NewTree(fx, "VSU Saber Offset Pose", BlendTreeType.Direct, null);
            var children = new List<ChildMotion>();
            foreach (bool left in new[] { true, false })
            {
                foreach (SaberAxis a in Axes)
                {
                    string param = SaberOffsetNames.Live(a, left, o.PerHand);
                    BlendTree axisTree = NewTree(fx, $"{a} {SaberOffsetNames.Hand(left)}", BlendTreeType.Simple1D, param);
                    AnimationClip[] c = clips[(a, left)];
                    axisTree.useAutomaticThresholds = false;
                    axisTree.children = new[]
                    {
                        new ChildMotion { motion = c[0], threshold = 0f, timeScale = 1f },
                        new ChildMotion { motion = c[1], threshold = 0.5f, timeScale = 1f },
                        new ChildMotion { motion = c[2], threshold = 1f, timeScale = 1f }
                    };
                    children.Add(new ChildMotion { motion = axisTree, directBlendParameter = SaberOffsetNames.OneParam, timeScale = 1f });
                }
            }
            foreach (Motion m in extra)
                children.Add(new ChildMotion { motion = m, directBlendParameter = SaberOffsetNames.OneParam, timeScale = 1f });
            tree.children = children.ToArray();
            AnimatorState state = AddState(sm, "Pose", null, true, new Vector3(300, 150));
            state.motion = tree;
            sm.defaultState = state;
        }

        private static void AddSabersLayer(AnimatorController fx, AnimationClip on, AnimationClip off, bool wd, VSUSaberOffsetInstall record)
        {
            AnimatorStateMachine sm = NewLayer(fx, SaberOffsetNames.LayerSabers, record);
            AnimatorState shown = AddState(sm, "On", on, wd, new Vector3(300, 100));
            AnimatorState hidden = AddState(sm, "Off", off, wd, new Vector3(300, 200));
            sm.defaultState = shown;
            Transition(shown, hidden, (AnimatorConditionMode.IfNot, 0, SaberOffsetNames.SabersParam));
            Transition(hidden, shown, (AnimatorConditionMode.If, 0, SaberOffsetNames.SabersParam));
        }

        internal static AnimatorStateMachine NewLayer(AnimatorController fx, string name, VSUSaberOffsetInstall record)
        {
            var sm = new AnimatorStateMachine { name = name, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(sm, fx);
            Undo.RegisterCreatedObjectUndo(sm, ApplyName);
            sm.entryPosition = new Vector3(30, 50);
            sm.anyStatePosition = new Vector3(30, 0);
            sm.exitPosition = new Vector3(30, 100);
            Undo.RecordObject(fx, ApplyName);
            fx.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = sm, defaultWeight = 1f });
            if (record != null) record.fxLayers.Add(name);
            return sm;
        }

        internal static BlendTree NewTree(AnimatorController fx, string name, BlendTreeType type, string param)
        {
            var t = new BlendTree { name = name, blendType = type, hideFlags = HideFlags.HideInHierarchy };
            t.blendParameter = param ?? SaberOffsetNames.OneParam;
            AssetDatabase.AddObjectToAsset(t, fx);
            Undo.RegisterCreatedObjectUndo(t, ApplyName);
            return t;
        }

        internal static AnimatorState AddState(AnimatorStateMachine sm, string name, Motion motion, bool wd, Vector3 pos)
        {
            AnimatorState s = sm.AddState(name, pos);
            s.motion = motion;
            s.writeDefaultValues = wd;
            return s;
        }

        internal static AnimatorStateTransition Transition(AnimatorState from, AnimatorState to, params (AnimatorConditionMode mode, float threshold, string param)[] conditions)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            t.hasExitTime = false;
            t.exitTime = 0f;
            t.duration = 0f;
            t.hasFixedDuration = true;
            t.canTransitionToSelf = false;
            foreach (var c in conditions) t.AddCondition(c.mode, c.threshold, c.param);
            return t;
        }

        private static void Driver(AnimatorState state, Action<VRCAvatarParameterDriver> fill)
        {
            var d = state.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            Undo.RegisterCreatedObjectUndo(d, ApplyName);
            d.localOnly = true;
            d.parameters = new List<VRC_AvatarParameterDriver.Parameter>();
            fill(d);
        }

        private static AnimationClip[] AxisClips(string folder, Transform avatarRoot, Transform offset, Transform scale, SaberAxis axis, bool left)
        {
            string offsetPath = AnimationUtility.CalculateTransformPath(offset, avatarRoot);
            string scalePath = AnimationUtility.CalculateTransformPath(scale, avatarRoot);
            bool mirror = left && (axis == SaberAxis.PosX || axis == SaberAxis.RotY || axis == SaberAxis.RotZ);
            float sign = mirror ? -1f : 1f;
            var result = new AnimationClip[3];
            for (int i = 0; i < 3; i++)
            {
                string label = i == 0 ? "Min" : i == 1 ? "Mid" : "Max";
                int step = i;
                result[i] = Clip(folder, $"{axis} {SaberOffsetNames.Hand(left)} {label}", clip =>
                {
                    if (axis == SaberAxis.Scale)
                    {
                        float v = step == 0 ? SaberOffsetNames.ScaleMin : step == 1 ? 1f : SaberOffsetNames.ScaleMax;
                        foreach (string c in new[] { "x", "y", "z" })
                            SetConstant(clip, EditorCurveBinding.FloatCurve(scalePath, typeof(Transform), "m_LocalScale." + c), v);
                    }
                    else
                    {
                        bool rotation = axis == SaberAxis.RotX || axis == SaberAxis.RotY || axis == SaberAxis.RotZ;
                        float range = rotation ? SaberOffsetNames.RotationRange : SaberOffsetNames.PositionRange;
                        float v = (step - 1) * range * sign;
                        string component = axis.ToString().Substring(3).ToLowerInvariant();
                        string property = "Sources.source0." + (rotation ? "ParentRotationOffset." : "ParentPositionOffset.") + component;
                        SetConstant(clip, EditorCurveBinding.FloatCurve(offsetPath, typeof(VRCParentConstraint), property), v);
                    }
                });
            }
            return result;
        }

        private static AnimationClip VisibilityClip(string folder, string name, Transform avatarRoot, Transform leftSlot, Transform rightSlot, bool on) =>
            Clip(folder, name, clip =>
            {
                foreach (Transform slot in new[] { leftSlot, rightSlot })
                    SetConstant(clip, EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(slot, avatarRoot), typeof(GameObject), "m_IsActive"), on ? 1f : 0f);
            });

        internal static AnimationClip Clip(string folder, string name, Action<AnimationClip> fill)
        {
            string path = folder + "/Clips/" + name + ".anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip != null)
            {
                Undo.RegisterCompleteObjectUndo(clip, ApplyName);
                clip.ClearCurves();
                fill(clip);
                EditorUtility.SetDirty(clip);
                return clip;
            }
            clip = new AnimationClip { name = name };
            fill(clip);
            AssetDatabase.CreateAsset(clip, path);
            return clip;
        }

        internal static void SetConstant(AnimationClip clip, EditorCurveBinding binding, float value)
        {
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(new Keyframe(0f, value), new Keyframe(1f / 60f, value)));
        }

        private static void SyncExpressionParameters(VRCAvatarDescriptor avatar, string folder, SaberOffsetOptions o,
            VSUSaberOffsetInstall record, SaberOffsetReport r, List<(Object asset, string path)> pending)
        {
            EnsureExpressions(avatar, folder, record, r, pending);
            VRCExpressionParameters ps = avatar.expressionParameters;
            Undo.RecordObject(ps, ApplyName);
            Dictionary<string, ExpressionParameter> planned = PlannedParameters(o).ToDictionary(p => p.name);
            var list = new List<ExpressionParameter>();
            var seen = new HashSet<string>();
            foreach (ExpressionParameter p in ps.parameters ?? new ExpressionParameter[0])
            {
                if (p != null && IsOwnParam(p.name))
                {
                    if (!planned.TryGetValue(p.name, out ExpressionParameter want) || !seen.Add(p.name)) continue;
                    if (p.valueType != want.valueType || p.saved != want.saved || p.networkSynced != want.networkSynced)
                    {
                        list.Add(want);
                        continue;
                    }
                }
                list.Add(p);
            }
            foreach (ExpressionParameter p in planned.Values)
                if (!seen.Contains(p.name)) list.Add(p);
            ps.parameters = list.ToArray();
            record.expressionParameters = planned.Keys.ToList();
            EditorUtility.SetDirty(ps);
        }

        private static void EnsureExpressions(VRCAvatarDescriptor avatar, string folder, VSUSaberOffsetInstall record, SaberOffsetReport r,
            List<(Object asset, string path)> pending)
        {
            if (avatar.expressionParameters != null && !EditorUtility.IsPersistent(avatar.expressionParameters) ||
                avatar.expressionsMenu != null && !EditorUtility.IsPersistent(avatar.expressionsMenu))
            {
                Undo.RecordObject(avatar, ApplyName);
                if (avatar.expressionParameters != null && !EditorUtility.IsPersistent(avatar.expressionParameters)) avatar.expressionParameters = null;
                if (avatar.expressionsMenu != null && !EditorUtility.IsPersistent(avatar.expressionsMenu)) avatar.expressionsMenu = null;
            }
            if (avatar.customExpressions && avatar.expressionParameters != null && avatar.expressionsMenu != null) return;
            Undo.RecordObject(avatar, ApplyName);
            if (!avatar.customExpressions)
            {
                record.enabledCustomExpressions = true;
                avatar.customExpressions = true;
            }
            if (avatar.expressionParameters == null)
            {
                string path = folder + "/Parameters.asset";
                var ps = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
                if (ps == null)
                {
                    ps = ScriptableObject.CreateInstance<VRCExpressionParameters>();
                    ps.name = "Parameters";
                    ps.parameters = new ExpressionParameter[0];
                    pending.Add((ps, path));
                }
                avatar.expressionParameters = ps;
                record.createdExpressions = true;
                r.notes.Add("Made new expression parameters in " + folder + " because your avatar had none.");
            }
            if (avatar.expressionsMenu == null)
            {
                string path = folder + "/Menu.asset";
                var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
                if (menu == null)
                {
                    menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                    menu.name = "Menu";
                    pending.Add((menu, path));
                }
                avatar.expressionsMenu = menu;
                record.createdExpressions = true;
                r.notes.Add("Made a new expressions menu in " + folder + " because your avatar had none.");
            }
            EditorUtility.SetDirty(avatar);
        }

        private static void SyncMenu(VRCAvatarDescriptor avatar, string folder, SaberOffsetOptions o, VSUSaberOffsetInstall record)
        {
            VRCExpressionsMenu target = o.targetMenu != null ? o.targetMenu : avatar.expressionsMenu;
            VRCExpressionsMenu own = BuildMenus(folder, o);

            var visited = new HashSet<VRCExpressionsMenu>();
            var elsewhere = new List<VRCExpressionsMenu> { avatar.expressionsMenu };
            if (record.menu is VRCExpressionsMenu old) elsewhere.Add(old);
            foreach (VRCExpressionsMenu m in elsewhere)
                if (m != target) RemoveEntries(m, record, null, visited, ApplyName);

            Undo.RecordObject(target, ApplyName);
            VRCExpressionsMenu.Control entry = target.controls.FirstOrDefault(c => IsOwnEntry(c, record));
            if (entry == null)
            {
                entry = new VRCExpressionsMenu.Control();
                target.controls.Add(entry);
            }
            entry.name = SaberOffsetNames.MenuName;
            entry.type = VRCExpressionsMenu.Control.ControlType.SubMenu;
            entry.subMenu = own;
            entry.icon = Icon(SaberOffsetNames.IconMenu);
            for (int i = target.controls.Count - 1; i >= 0; i--)
                if (target.controls[i] != entry && IsOwnEntry(target.controls[i], record))
                    target.controls.RemoveAt(i);
            EditorUtility.SetDirty(target);
            record.menu = target;
            record.subMenu = own;
        }

        private static VRCExpressionsMenu BuildMenus(string folder, SaberOffsetOptions o)
        {
            var rootControls = new List<VRCExpressionsMenu.Control>
            {
                Toggle("Sabers", SaberOffsetNames.SabersParam, 1, SaberOffsetNames.IconSabers)
            };
            if (o.simple)
            {
                var slots = new List<VRCExpressionsMenu.Control>();
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++)
                {
                    var controls = new List<VRCExpressionsMenu.Control> { Toggle("Enable", SaberOffsetNames.SlotParam, SaberOffsetNames.SlotValue(false, s), SaberOffsetNames.SlotIcon(s)) };
                    foreach (SaberAxis a in Axes) controls.Add(Radial(a, SaberOffsetNames.Simple(s, a)));
                    slots.Add(SubMenu($"Slot {s}", Menu(folder, $"Simple Slot {s}", controls), SaberOffsetNames.SlotIcon(s)));
                }
                rootControls.Add(SubMenu("Simple", Menu(folder, "Simple", slots), SaberOffsetNames.IconSimple));
            }
            if (o.advanced)
            {
                var slots = new List<VRCExpressionsMenu.Control>();
                for (int s = 1; s <= SaberOffsetNames.SlotCount; s++)
                {
                    int value = SaberOffsetNames.SlotValue(true, s);
                    var controls = new List<VRCExpressionsMenu.Control> { Toggle("Enable", SaberOffsetNames.SlotParam, value, SaberOffsetNames.SlotIcon(s)) };
                    foreach (bool left in new[] { true, false })
                    {
                        string side = left ? "Left" : "Right";
                        var hand = new List<VRCExpressionsMenu.Control> { Toggle("Enable", SaberOffsetNames.SlotParam, value, SaberOffsetNames.SlotIcon(s)) };
                        foreach (SaberAxis a in Axes) hand.Add(Radial(a, SaberOffsetNames.Advanced(s, a, left)));
                        controls.Add(SubMenu(side, Menu(folder, $"Advanced Slot {s} {side}", hand), left ? SaberOffsetNames.IconLeft : SaberOffsetNames.IconRight));
                    }
                    slots.Add(SubMenu($"Slot {s}", Menu(folder, $"Advanced Slot {s}", controls), SaberOffsetNames.SlotIcon(s)));
                }
                rootControls.Add(SubMenu("Advanced", Menu(folder, "Advanced", slots), SaberOffsetNames.IconAdvanced));
            }
            return Menu(folder, SaberOffsetNames.MenuName, rootControls);
        }

        private static VRCExpressionsMenu Menu(string folder, string name, List<VRCExpressionsMenu.Control> controls)
        {
            string path = folder + "/Menus/" + name + ".asset";
            var m = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
            if (m != null)
            {
                Undo.RecordObject(m, ApplyName);
                m.controls = controls;
                EditorUtility.SetDirty(m);
                return m;
            }
            m = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            m.name = name;
            m.controls = controls;
            AssetDatabase.CreateAsset(m, path);
            EditorUtility.SetDirty(m);
            return m;
        }

        public static Texture2D Icon(string name) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(SaberOffsetNames.IconFolder + "/" + name + ".png");

        private static VRCExpressionsMenu.Control Toggle(string name, string param, int value, string icon) => new VRCExpressionsMenu.Control
        {
            name = name,
            icon = Icon(icon),
            type = VRCExpressionsMenu.Control.ControlType.Toggle,
            parameter = new VRCExpressionsMenu.Control.Parameter { name = param },
            value = value
        };

        private static VRCExpressionsMenu.Control Radial(SaberAxis axis, string param) => new VRCExpressionsMenu.Control
        {
            name = SaberOffsetNames.AxisLabel(axis),
            icon = Icon(SaberOffsetNames.AxisIcon(axis)),
            type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
            subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = param } }
        };

        private static VRCExpressionsMenu.Control SubMenu(string name, VRCExpressionsMenu menu, string icon) => new VRCExpressionsMenu.Control
        {
            name = name,
            icon = Icon(icon),
            type = VRCExpressionsMenu.Control.ControlType.SubMenu,
            subMenu = menu
        };

        private static ExpressionParameter NewParam(string name, ExpressionValueType type, float def, bool saved, bool synced) =>
            new ExpressionParameter { name = name, valueType = type, defaultValue = def, saved = saved, networkSynced = synced };

        public static SaberOffsetReport Remove(VRCAvatarDescriptor avatar)
        {
            var r = new SaberOffsetReport();
            if (avatar == null)
            {
                r.errors.Add("Pick an avatar.");
                return r;
            }
            if (!IsInstalled(avatar))
            {
                r.errors.Add("No saber setup found on this avatar.");
                return r;
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(RemoveName);
            VSUSaberOffsetInstall record = FindInstall(avatar);
            var folders = new HashSet<string>();
            if (record != null && !string.IsNullOrEmpty(record.generatedFolder)) folders.Add(record.generatedFolder);

            foreach (Transform own in FindOwnObjects(avatar))
            {
                Unpack(own);
                Transform slot = FindDeep(own, SaberOffsetNames.SaberSlot);
                if (slot == null) continue;
                foreach (Transform child in slot.Cast<Transform>().ToList())
                {
                    VSUSaberOffsetInstall.MovedObject moved = record?.movedObjects.FirstOrDefault(m => m != null && m.target == child);
                    Transform parent = moved != null && moved.originalParent != null ? moved.originalParent : own.parent;
                    Move(child, parent, true, RemoveName);
                    if (moved != null && moved.originalParent != null)
                        child.SetSiblingIndex(Mathf.Min(moved.originalSiblingIndex, parent.childCount - 1));
                    else
                        r.notes.Add($"\"{child.name}\" was moved out of the saber slot to \"{parent.name}\".");
                    if (moved != null && moved.activated)
                    {
                        Undo.RecordObject(child.gameObject, RemoveName);
                        child.gameObject.SetActive(false);
                    }
                }
            }
            Undo.IncrementCurrentGroup();
            foreach (Transform own in FindOwnObjects(avatar)) Undo.DestroyObjectImmediate(own.gameObject);

            AnimatorController fx = record != null && record.fxController is AnimatorController rc ? rc : GetFx(avatar);
            if (fx != null)
            {
                foreach (AnimationClip clip in LayerClips(fx)) AddFolder(folders, clip);
                RemoveOwnLayers(fx, RemoveName);
                Undo.RecordObject(fx, RemoveName);
                bool isLocalOurs = record != null && record.fxParameters.Contains(SaberOffsetNames.IsLocal);
                for (int i = fx.parameters.Length - 1; i >= 0; i--)
                {
                    string n = fx.parameters[i].name;
                    if (IsOwnParam(n) || (isLocalOurs && n == SaberOffsetNames.IsLocal && !UsedElsewhere(fx, n)))
                        fx.RemoveParameter(i);
                }
                EditorUtility.SetDirty(fx);
            }

            if (avatar.expressionParameters != null)
            {
                VRCExpressionParameters ps = avatar.expressionParameters;
                Undo.RecordObject(ps, RemoveName);
                ps.parameters = (ps.parameters ?? new ExpressionParameter[0]).Where(p => p == null || !IsOwnParam(p.name)).ToArray();
                EditorUtility.SetDirty(ps);
            }
            var visited = new HashSet<VRCExpressionsMenu>();
            RemoveEntries(avatar.expressionsMenu, record, folders, visited, RemoveName);
            if (record != null && record.menu is VRCExpressionsMenu m0) RemoveEntries(m0, record, folders, visited, RemoveName);

            if (record != null)
            {
                Undo.RecordObject(avatar, RemoveName);
                if (record.createdFxController)
                {
                    int i = FxLayerIndex(avatar);
                    if (i >= 0 && avatar.baseAnimationLayers[i].animatorController == record.fxController)
                    {
                        avatar.baseAnimationLayers[i].isDefault = true;
                        avatar.baseAnimationLayers[i].animatorController = null;
                    }
                    if (record.addedLayerTypes.Count > 0)
                        avatar.baseAnimationLayers = avatar.baseAnimationLayers
                            .Where(l => !record.addedLayerTypes.Contains((int)l.type) || (!l.isDefault && l.animatorController != null))
                            .ToArray();
                    if (record.enabledCustomLayers) avatar.customizeAnimationLayers = false;
                }
                if (record.createdExpressions)
                {
                    if (avatar.expressionParameters != null && IsInFolder(avatar.expressionParameters, record.generatedFolder))
                        avatar.expressionParameters = null;
                    if (avatar.expressionsMenu != null && IsInFolder(avatar.expressionsMenu, record.generatedFolder))
                        avatar.expressionsMenu = null;
                    if (record.enabledCustomExpressions) avatar.customExpressions = false;
                }
                EditorUtility.SetDirty(avatar);
                Undo.DestroyObjectImmediate(record);
            }

            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();

            foreach (string folder in folders)
            {
                if (!folder.StartsWith(SaberOffsetNames.GeneratedRoot + "/", StringComparison.Ordinal)) continue;
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
            DeleteIfEmpty(SaberOffsetNames.GeneratedRoot);
            DeleteIfEmpty(Path.GetDirectoryName(SaberOffsetNames.GeneratedRoot)?.Replace('\\', '/'));
            r.notes.Add("Removed the setup and put your saber models back in their old places.");
            r.removed = true;
            return r;
        }

        private static bool IsOwnEntry(VRCExpressionsMenu.Control c, VSUSaberOffsetInstall record)
        {
            if (c == null || c.type != VRCExpressionsMenu.Control.ControlType.SubMenu) return false;
            if (c.subMenu == null) return c.name == SaberOffsetNames.MenuName && record != null;
            return (record != null && c.subMenu == record.subMenu) ||
                   (c.name == SaberOffsetNames.MenuName && IsInFolder(c.subMenu, SaberOffsetNames.GeneratedRoot));
        }

        private static void RemoveEntries(VRCExpressionsMenu menu, VSUSaberOffsetInstall record, HashSet<string> folders,
            HashSet<VRCExpressionsMenu> visited, string undoName)
        {
            if (menu == null || !visited.Add(menu) || menu.controls == null) return;
            bool changed = false;
            for (int i = menu.controls.Count - 1; i >= 0; i--)
            {
                VRCExpressionsMenu.Control c = menu.controls[i];
                if (c == null || c.type != VRCExpressionsMenu.Control.ControlType.SubMenu) continue;
                bool ours = c.subMenu == null
                    ? c.name == SaberOffsetNames.MenuName && record != null && ReferenceEquals(record.menu, menu)
                    : IsOwnEntry(c, record);
                if (ours)
                {
                    if (!changed) Undo.RecordObject(menu, undoName);
                    if (folders != null) AddFolder(folders, c.subMenu);
                    menu.controls.RemoveAt(i);
                    changed = true;
                }
                else if (c.subMenu != null && !IsInFolder(c.subMenu, SaberOffsetNames.GeneratedRoot))
                {
                    RemoveEntries(c.subMenu, record, folders, visited, undoName);
                }
            }
            if (changed) EditorUtility.SetDirty(menu);
        }

        private static IEnumerable<bool> Hands(bool perHand) => perHand ? new[] { true, false } : new[] { true };

        public static bool IsOwnParam(string name) => name != null &&
            (name.StartsWith(SaberOffsetNames.Prefix, StringComparison.Ordinal) || name.StartsWith(SaberTricks.ParamPrefix, StringComparison.Ordinal));

        private static bool IsOwnLayer(string name) => name != null && name.StartsWith(SaberOffsetNames.LayerPrefix, StringComparison.Ordinal);

        private static bool IsOwnTransform(VRCAvatarDescriptor avatar, Transform t) =>
            t != null && FindOwnObjects(avatar).Any(root => t.IsChildOf(root));

        public static List<Transform> FindOwnObjects(VRCAvatarDescriptor avatar)
        {
            var list = new List<Transform>();
            foreach (Transform t in avatar.GetComponentsInChildren<Transform>(true))
            {
                if ((t.name == SaberOffsetNames.RootLeft || t.name == SaberOffsetNames.RootRight) &&
                    t.Find(SaberOffsetNames.Offset) != null)
                    list.Add(t);
                else if (t.name == SaberTricks.Contacts && t.parent == avatar.transform)
                    list.Add(t);
            }
            return list;
        }

        private static Transform FindRoot(VRCAvatarDescriptor avatar, bool left)
        {
            VSUSaberOffsetInstall record = FindInstall(avatar);
            Transform root = record != null ? (left ? record.leftRoot : record.rightRoot) : null;
            if (root == null && avatar != null)
                root = FindOwnObjects(avatar).FirstOrDefault(t => t.name == (left ? SaberOffsetNames.RootLeft : SaberOffsetNames.RootRight));
            return root;
        }

        public static Transform FindSlot(VRCAvatarDescriptor avatar, bool left)
        {
            Transform root = FindRoot(avatar, left);
            return root != null ? FindDeep(root, SaberOffsetNames.SaberSlot) : null;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void CollectSubAssets(AnimatorStateMachine sm, string path, HashSet<Object> result)
        {
            if (sm == null || !result.Add(sm)) return;
            foreach (StateMachineBehaviour b in sm.behaviours) result.Add(b);
            foreach (AnimatorStateTransition t in sm.anyStateTransitions) result.Add(t);
            foreach (AnimatorTransition t in sm.entryTransitions) result.Add(t);
            foreach (ChildAnimatorState c in sm.states)
            {
                result.Add(c.state);
                foreach (StateMachineBehaviour b in c.state.behaviours) result.Add(b);
                foreach (AnimatorStateTransition t in c.state.transitions) result.Add(t);
                CollectTree(c.state.motion, path, result);
            }
            foreach (ChildAnimatorStateMachine c in sm.stateMachines) CollectSubAssets(c.stateMachine, path, result);
            result.RemoveWhere(o => o == null || AssetDatabase.GetAssetPath(o) != path);
        }

        private static void CollectTree(Motion m, string path, HashSet<Object> result)
        {
            if (!(m is BlendTree t) || AssetDatabase.GetAssetPath(t) != path || !result.Add(t)) return;
            foreach (ChildMotion c in t.children) CollectTree(c.motion, path, result);
        }

        private static IEnumerable<AnimationClip> LayerClips(AnimatorController fx)
        {
            foreach (AnimatorControllerLayer l in fx.layers)
            {
                if (!IsOwnLayer(l.name) || l.stateMachine == null) continue;
                foreach (ChildAnimatorState s in l.stateMachine.states)
                    foreach (AnimationClip c in Clips(s.state.motion))
                        yield return c;
            }
        }

        private static IEnumerable<AnimationClip> Clips(Motion m)
        {
            if (m is AnimationClip c) yield return c;
            else if (m is BlendTree t)
                foreach (ChildMotion child in t.children)
                    foreach (AnimationClip x in Clips(child.motion))
                        yield return x;
        }

        private static bool UsedElsewhere(AnimatorController fx, string param)
        {
            foreach (AnimatorControllerLayer l in fx.layers)
                if (UsedIn(l.stateMachine, param)) return true;
            return false;
        }

        private static bool UsedIn(AnimatorStateMachine sm, string param)
        {
            if (sm == null) return false;
            IEnumerable<AnimatorTransitionBase> transitions = sm.anyStateTransitions.Cast<AnimatorTransitionBase>()
                .Concat(sm.entryTransitions)
                .Concat(sm.states.SelectMany(s => s.state.transitions));
            if (transitions.Any(t => t.conditions.Any(c => c.parameter == param))) return true;
            if (sm.states.Any(s => TreeUses(s.state.motion, param))) return true;
            return sm.stateMachines.Any(c => UsedIn(c.stateMachine, param));
        }

        private static bool TreeUses(Motion m, string param)
        {
            if (!(m is BlendTree t)) return false;
            if (t.blendParameter == param || t.blendParameterY == param) return true;
            return t.children.Any(c => c.directBlendParameter == param || TreeUses(c.motion, param));
        }

        private static string CreateGeneratedFolder(string avatarName)
        {
            EnsureFolder(SaberOffsetNames.GeneratedRoot);
            string safe = new string(avatarName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == '/' ? '_' : ch).ToArray()).Trim();
            if (safe.Length == 0) safe = "Avatar";
            string folder = AssetDatabase.GenerateUniqueAssetPath(SaberOffsetNames.GeneratedRoot + "/" + safe);
            EnsureFolder(folder);
            return folder;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static void DeleteIfEmpty(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder)) return;
            if (AssetDatabase.FindAssets("", new[] { folder }).Length == 0) AssetDatabase.DeleteAsset(folder);
        }

        private static void AddFolder(HashSet<string> folders, Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            if (!path.StartsWith(SaberOffsetNames.GeneratedRoot + "/", StringComparison.Ordinal)) return;
            string rest = path.Substring(SaberOffsetNames.GeneratedRoot.Length + 1);
            int slash = rest.IndexOf('/');
            if (slash > 0) folders.Add(SaberOffsetNames.GeneratedRoot + "/" + rest.Substring(0, slash));
        }

        private static bool IsInFolder(Object asset, string folder)
        {
            if (asset == null || string.IsNullOrEmpty(folder)) return false;
            return AssetDatabase.GetAssetPath(asset).StartsWith(folder + "/", StringComparison.Ordinal);
        }

        private static bool IsInPackage(Object asset) =>
            AssetDatabase.GetAssetPath(asset).StartsWith("Packages/", StringComparison.Ordinal);
    }
}
