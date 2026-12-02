
namespace KatSoftware.JetSim.Tacview.Runtime
{
    public enum ObjectColor
    {
        Red,
        Orange,
        Yellow,
        Green,
        Cyan,
        Blue,
        Violet
    }

    /// <summary>How a weapon is recorded: guided ones are sampled as they fly, bombs only where they start and end. The table shows ground attack missiles with their own model.</summary>
    public enum TV_WeaponKind
    {
        Guided,
        Bomb,
        GuidedGroundAttack
    }

    /// <summary>What the labels and lines show. Custom is what a player has after changing one thing.</summary>
    public enum TV_DeclutterLevel
    {
        NoLabels,
        NamesOnly,
        Default,
        Debrief = 4, // 3 is Custom.
    }

    /// <summary>One of a table's two focus slots.</summary>
    public enum TV_FocusSlot
    {
        Slot1,
        Slot2,
    }

    /// <summary>Which pack a UI's icons are from.</summary>
    public enum TV_IconPack
    {
        Lucide,
        Tabler,
        Phosphor,
        Material,
        FontAwesome
    }

    public static class ObjectColorExtensions
    {
        public static string UdonEnumToString(this ObjectColor color)
        {
            // ReSharper disable once ConvertSwitchStatementToSwitchExpression
            switch (color)
            {
                case ObjectColor.Red:
                    return "Red";
                case ObjectColor.Orange:
                    return "Orange";
                case ObjectColor.Yellow:
                    return "Yellow";
                case ObjectColor.Green:
                    return "Green";
                case ObjectColor.Cyan:
                    return "Cyan";
                case ObjectColor.Blue:
                    return "Blue";
                case ObjectColor.Violet:
                    return "Violet";
                default:
                    return "Unknown";
            }
        }
    }
}
