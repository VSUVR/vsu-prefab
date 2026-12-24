using System.Collections.Generic;
using UnityEngine;

namespace VSU.SaberOffset.Editor
{
    public static class SaberRig
    {
        public struct Rest
        {
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
            public bool fromHumanoidTPose;
            public bool nonUniformScale;
        }

        public static void FindHands(Animator animator, out Transform left, out Transform right)
        {
            left = right = null;
            if (animator == null || !animator.isHuman) return;
            left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        }

        public static Rest ComputeRest(Transform avatarRoot, Animator animator, Transform hand, bool left)
        {
            HumanBodyBones handBone = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
            bool humanoid = animator != null && animator.isHuman && animator.avatar != null &&
                            animator.GetBoneTransform(handBone) == hand;

            SkeletonBone[] skeleton = humanoid ? animator.avatar.humanDescription.skeleton : null;
            if (skeleton == null || skeleton.Length == 0) return Measure(avatarRoot, animator, hand, left, false);

            var tpose = new Dictionary<string, SkeletonBone>();
            foreach (SkeletonBone b in skeleton)
                if (!string.IsNullOrEmpty(b.name) && !tpose.ContainsKey(b.name)) tpose.Add(b.name, b);
            Transform[] all = animator.GetComponentsInChildren<Transform>(true);
            var saved = new List<(Transform t, Vector3 p, Quaternion r, Vector3 s)>(all.Length);
            foreach (Transform t in all) saved.Add((t, t.localPosition, t.localRotation, t.localScale));
            try
            {
                foreach (Transform t in all)
                {
                    if (t == animator.transform || !tpose.TryGetValue(t.name, out SkeletonBone b)) continue;
                    t.localPosition = b.position;
                    t.localRotation = b.rotation;
                    t.localScale = b.scale;
                }
                return Measure(avatarRoot, animator, hand, left, true);
            }
            finally
            {
                foreach (var s in saved)
                {
                    if (s.t == null) continue;
                    s.t.localPosition = s.p;
                    s.t.localRotation = s.r;
                    s.t.localScale = s.s;
                }
            }
        }

        private static Rest Measure(Transform avatarRoot, Animator animator, Transform hand, bool left, bool tpose)
        {
            Transform lower = null, middle = null;
            if (animator != null && animator.isHuman)
            {
                lower = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                middle = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            }
            if (lower == null) lower = hand.parent;

            Vector3 handPos = hand.position;
            Vector3 forward = avatarRoot.forward;

            Vector3 f;
            float palm;
            if (middle != null && (middle.position - handPos).sqrMagnitude > 1e-8f)
            {
                f = (middle.position - handPos).normalized;
                palm = 0.5f * Vector3.Distance(middle.position, handPos);
            }
            else if (lower != null && (handPos - lower.position).sqrMagnitude > 1e-8f)
            {
                f = (handPos - lower.position).normalized;
                palm = 0.3f * Vector3.Distance(handPos, lower.position);
            }
            else
            {
                f = left ? -avatarRoot.right : avatarRoot.right;
                palm = 0.04f;
            }

            Vector3 z = forward - f * Vector3.Dot(forward, f);
            if (z.sqrMagnitude < 1e-6f) z = Vector3.Cross(f, left ? avatarRoot.up : -avatarRoot.up);
            z.Normalize();
            Vector3 y = (f - z * Vector3.Dot(f, z)).normalized;
            Quaternion restWorld = Quaternion.LookRotation(z, y);
            Vector3 grip = handPos + y * palm;

            Vector3 lossy = hand.lossyScale;
            float s = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f;
            bool nonUniform = Mathf.Abs(lossy.x - lossy.y) > 0.001f * s || Mathf.Abs(lossy.x - lossy.z) > 0.001f * s;
            if (s < 1e-6f) s = 1f;

            return new Rest
            {
                localPosition = hand.InverseTransformPoint(grip),
                localRotation = Quaternion.Inverse(hand.rotation) * restWorld,
                localScale = Vector3.one / s,
                fromHumanoidTPose = tpose,
                nonUniformScale = nonUniform
            };
        }
    }
}
