using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace VSU.SaberOffset.Editor
{
    public readonly struct SaberOffsetMessage
    {
        public readonly string text;
        public readonly MessageType type;

        public SaberOffsetMessage(string text, MessageType type)
        {
            this.text = text;
            this.type = type;
        }
    }

    public class SaberOffsetSetupWindow : EditorWindow
    {
        [SerializeField] private VRCAvatarDescriptor avatar;
        [SerializeField] private string avatarId = "";
        [SerializeField] private SaberOffsetOptions options = new SaberOffsetOptions();
        private SaberOffsetReport lastReport;
        private Vector2 scroll;
        private GUIStyle titleStyle;
        private GUIStyle wrapStyle;
        private GUIStyle pageStyle;
        private Texture2D logo;
        private SaberOffsetUpdateResult update;

        public const string RemoveWarning = "Apply will remove the saber setup from this avatar because Simple and Advanced are off.";

        [MenuItem(SaberOffsetNames.WindowMenu, priority = 100)]
        public static void Open()
        {
            var w = GetWindow<SaberOffsetSetupWindow>();
            w.titleContent = new GUIContent(SaberOffsetNames.Title);
            w.minSize = new Vector2(380, 560);
            if (w.avatar == null && Selection.activeGameObject != null)
            {
                var picked = Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>();
                if (picked != null) w.SetAvatar(picked);
            }
            w.Show();
        }

        public VRCAvatarDescriptor Avatar => avatar;
        public SaberOffsetOptions Options => options;
        public SaberOffsetReport LastReport => lastReport;
        public SaberOffsetUpdateResult UpdateResult => update;

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayMode;
            RestoreAvatar();
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
        }

        private void OnFocus() => RestoreAvatar();

        private void OnHierarchyChange()
        {
            if (avatar == null && RestoreAvatar()) Repaint();
        }

        private void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode && RestoreAvatar()) Repaint();
        }

        private bool RestoreAvatar()
        {
            if (avatar != null || string.IsNullOrEmpty(avatarId) || EditorApplication.isPlayingOrWillChangePlaymode) return false;
            if (!GlobalObjectId.TryParse(avatarId, out GlobalObjectId id)) return false;
            avatar = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as VRCAvatarDescriptor;
            if (avatar == null) return false;
            if (options.leftHand == null || options.rightHand == null) DetectHands();
            return true;
        }

        public void SetAvatar(VRCAvatarDescriptor a)
        {
            avatar = a;
            avatarId = a != null && !EditorUtility.IsPersistent(a) ? GlobalObjectId.GetGlobalObjectIdSlow(a).ToString() : "";
            lastReport = null;
            options.leftSaber = options.rightSaber = null;
            options.targetMenu = null;
            options.simple = options.advanced = true;
            DetectHands();
            VSUSaberOffsetInstall record = SaberOffsetInstaller.FindInstall(avatar);
            if (record != null)
            {
                SaberOffsetInstaller.ReadSettings(record, options);
                if (record.leftRoot != null && record.leftRoot.parent != null) options.leftHand = record.leftRoot.parent;
                if (record.rightRoot != null && record.rightRoot.parent != null) options.rightHand = record.rightRoot.parent;
            }
            options.leftSaber = FirstModel(true);
            options.rightSaber = FirstModel(false);
        }

        private Transform FirstModel(bool left)
        {
            Transform slot = avatar != null ? SaberOffsetInstaller.FindSlot(avatar, left) : null;
            return slot != null && slot.childCount > 0 ? slot.GetChild(0) : null;
        }

        private void DetectHands()
        {
            options.leftHand = options.rightHand = null;
            if (avatar == null) return;
            SaberRig.FindHands(avatar.GetComponent<Animator>(), out options.leftHand, out options.rightHand);
        }

        public SaberOffsetReport ApplyNow()
        {
            VRCAvatarDescriptor keep = avatar;
            string keepId = avatarId;
            lastReport = SaberOffsetInstaller.Apply(avatar, options);
            avatar = keep;
            avatarId = keepId;
            if (avatar != null && lastReport.Ok && SaberOffsetInstaller.FindInstall(avatar) != null)
            {
                options.leftSaber = FirstModel(true);
                options.rightSaber = FirstModel(false);
            }
            Repaint();
            return lastReport;
        }

        private void OnGUI()
        {
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
                wrapStyle = new GUIStyle(EditorStyles.label) { wordWrap = true };
                pageStyle = new GUIStyle { padding = new RectOffset(10, 10, 0, 0) };
            }
            if (logo == null) logo = SaberOffsetInstaller.Icon(SaberOffsetNames.IconLogo);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.BeginVertical(pageStyle);
            GUILayout.Space(10);
            if (logo != null)
            {
                Rect r = GUILayoutUtility.GetRect(72, 72, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(new Rect(r.center.x - 36, r.y, 72, 72), logo, ScaleMode.ScaleToFit);
                GUILayout.Space(6);
            }
            GUILayout.Label(SaberOffsetNames.Title, titleStyle);
            GUILayout.Space(10);

            EditorGUI.BeginChangeCheck();
            var picked = (VRCAvatarDescriptor)EditorGUILayout.ObjectField("Avatar", avatar, typeof(VRCAvatarDescriptor), true);
            if (EditorGUI.EndChangeCheck()) SetAvatar(picked);

            bool installed = SaberOffsetInstaller.IsInstalled(avatar);
            VSUSaberOffsetInstall record = SaberOffsetInstaller.FindInstall(avatar);
            if (avatar != null)
            {
                string status = !installed ? "Not applied yet."
                    : SaberOffsetInstaller.HasOlderSetup(avatar) ? "Applied with an older setup."
                    : record != null ? $"Applied with version {record.version}."
                    : "Applied without a setup record.";
                EditorGUILayout.LabelField("Status", status);
            }

            EditorGUI.BeginChangeCheck();
            Section("Modes");
            options.simple = EditorGUILayout.Toggle("Simple", options.simple);
            options.advanced = EditorGUILayout.Toggle("Advanced", options.advanced);

            Section("Hands");
            options.leftHand = (Transform)EditorGUILayout.ObjectField("Left hand", options.leftHand, typeof(Transform), true);
            options.rightHand = (Transform)EditorGUILayout.ObjectField("Right hand", options.rightHand, typeof(Transform), true);
            using (new EditorGUI.DisabledScope(avatar == null))
                if (GUILayout.Button("Detect from humanoid rig", GUILayout.ExpandWidth(true))) DetectHands();

            Section("Saber models");
            options.leftSaber = (Transform)EditorGUILayout.ObjectField("Left saber", options.leftSaber, typeof(Transform), true);
            options.rightSaber = (Transform)EditorGUILayout.ObjectField("Right saber", options.rightSaber, typeof(Transform), true);

            Section("Blade");
            options.bladeStart = EditorGUILayout.FloatField("Blade start (m)", options.bladeStart);
            options.bladeLength = EditorGUILayout.FloatField("Blade length (m)", options.bladeLength);

            Section("Menu");
            options.targetMenu = (VRCExpressionsMenu)EditorGUILayout.ObjectField("Add entry to", options.targetMenu, typeof(VRCExpressionsMenu), false);
            if (EditorGUI.EndChangeCheck()) lastReport = null;

            GUILayout.Space(10);
            SaberOffsetReport check = avatar != null ? SaberOffsetInstaller.Check(avatar, options) : null;
            foreach (SaberOffsetMessage m in Messages(check, lastReport, installed, options))
                EditorGUILayout.HelpBox(m.text, m.type);
            using (new EditorGUI.DisabledScope(avatar == null || (check != null && !check.Ok)))
            {
                if (GUILayout.Button("Apply", GUILayout.Height(32)))
                {
                    ApplyNow();
                    GUIUtility.ExitGUI();
                }
            }

            GUILayout.Space(14);
            using (new EditorGUI.DisabledScope(update.state == SaberOffsetUpdateState.Checking))
                if (GUILayout.Button("Check for Updates", GUILayout.ExpandWidth(true))) CheckForUpdates();
            if (update.state != SaberOffsetUpdateState.None) GUILayout.Label(update.Message, wrapStyle);
            if (update.state == SaberOffsetUpdateState.NewerAvailable && GUILayout.Button("Open Release Page", GUILayout.ExpandWidth(true)))
                Application.OpenURL(update.releaseUrl);
            GUILayout.Space(10);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        public static List<SaberOffsetMessage> Messages(SaberOffsetReport check, SaberOffsetReport last, bool installed, SaberOffsetOptions o)
        {
            var list = new List<SaberOffsetMessage>();
            void Add(string text, MessageType type)
            {
                if (!list.Exists(m => m.text == text)) list.Add(new SaberOffsetMessage(text, type));
            }
            if (last != null && last.removed)
            {
                if (installed) last = null;
                else check = null;
            }
            if (check != null)
            {
                foreach (string e in check.errors) Add(e, MessageType.Error);
                foreach (string w in check.warnings) Add(w, MessageType.Warning);
            }
            if (last != null)
            {
                foreach (string e in last.errors) Add(e, MessageType.Error);
                foreach (string w in last.warnings) Add(w, MessageType.Warning);
                foreach (string n in last.notes) Add(n, MessageType.Info);
            }
            if (installed && !o.AnyMode)
                Add(RemoveWarning, MessageType.Warning);
            return list;
        }

        public void CheckForUpdates()
        {
            update = new SaberOffsetUpdateResult(SaberOffsetUpdateState.Checking);
            SaberOffsetUpdateCheck.Start(result =>
            {
                if (this == null) return;
                update = result;
                Repaint();
            });
        }

        private static void Section(string label)
        {
            GUILayout.Space(8);
            GUILayout.Label(label, EditorStyles.boldLabel);
        }
    }
}
