namespace VSU.SaberOffset.Editor
{
    public enum SaberAxis
    {
        PosX,
        PosY,
        PosZ,
        RotX,
        RotY,
        RotZ,
        Scale
    }

    public static class SaberOffsetNames
    {
        public const string Version = "1.0.0";
        public const string Title = "Saber Offset Setup";
        public const string WindowMenu = "VSU/Setup Saber Offset";

        public const string TagLeft = "VSU.SaberL";
        public const string TagRight = "VSU.SaberR";
        public const string TagMatch = "VSU.Match1";
        public const string TagLength = "VSU.Match2";
        public const float MarkerRadius = 0.01f;

        public const string RootLeft = "VSU Saber L";
        public const string RootRight = "VSU Saber R";
        public const string Offset = "Offset";
        public const string Scale = "Scale";
        public const string SaberSlot = "Saber Slot";
        public const string MarkerLeft = "VSUMatchL";
        public const string MarkerRight = "VSUMatchR";

        public const float PositionRange = 0.2f;
        public const float RotationRange = 180f;
        public const float ScaleMin = 0.5f;
        public const float ScaleMax = 1.5f;

        public const string LayerPrefix = "VSU Saber Offset";
        public const string LayerSlots = "VSU Saber Offset Slots";
        public const string LayerPose = "VSU Saber Offset Pose";
        public const string LayerSabers = "VSU Saber Offset Sabers";
        public const string LayerTrickLeft = "VSU Saber Offset Trick L";
        public const string LayerTrickRight = "VSU Saber Offset Trick R";
        public const string Prefix = "VSUSaber/";
        public const string SlotParam = "VSUSaber/Slot";
        public const string SabersParam = "VSUSaber/Sabers";
        public const string OneParam = "VSUSaber/One";
        public const string IsLocal = "IsLocal";

        public const string MenuName = "Saber Offset";
        public const string GeneratedRoot = "Assets/VSU Prefab/Generated";
        public const string PackageRoot = "Packages/com.vsuvr.prefab";
        public const string IconFolder = PackageRoot + "/Icons";

        public const int SlotCount = 3;

        public const string IconLogo = "Logo";
        public const string IconMenu = "LogoMenu";
        public const string IconMain = "Offset";
        public const string IconSabers = "Saber";
        public const string IconSimple = "Hands";
        public const string IconAdvanced = "HandSeparate";
        public const string IconLeft = "LeftHand";
        public const string IconRight = "RightHand";

        public static string SlotIcon(int slot) => "Savestate" + slot;

        public static string Hand(bool left) => left ? "L" : "R";

        public static string Live(SaberAxis axis, bool left, bool perHand) =>
            perHand ? Prefix + axis + "_" + Hand(left) : Prefix + axis;

        public static string Simple(int slot, SaberAxis axis) => Prefix + "Simple" + slot + "/" + axis;

        public static string Advanced(int slot, SaberAxis axis, bool left) =>
            Prefix + "Advanced" + slot + "/" + axis + "_" + Hand(left);

        public static int SlotValue(bool advanced, int slot) => advanced ? SlotCount + slot : slot;

        public static string AxisLabel(SaberAxis axis)
        {
            switch (axis)
            {
                case SaberAxis.PosX: return "Position X";
                case SaberAxis.PosY: return "Position Y";
                case SaberAxis.PosZ: return "Position Z";
                case SaberAxis.RotX: return "Rotation X";
                case SaberAxis.RotY: return "Rotation Y";
                case SaberAxis.RotZ: return "Rotation Z";
                default: return "Scale";
            }
        }

        public static string AxisIcon(SaberAxis axis)
        {
            switch (axis)
            {
                case SaberAxis.PosX: return "OffsetPosX";
                case SaberAxis.PosY: return "OffsetPosY";
                case SaberAxis.PosZ: return "OffsetPosZ";
                case SaberAxis.RotX: return "OffsetRotX";
                case SaberAxis.RotY: return "OffsetRotY";
                case SaberAxis.RotZ: return "OffsetRotZ";
                default: return IconMain;
            }
        }
    }
}
