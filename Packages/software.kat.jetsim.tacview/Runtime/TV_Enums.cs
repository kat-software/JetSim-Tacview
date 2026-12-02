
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

    /// <summary>What a live label says, a line each. The same bits as TV_Preferences' settings.</summary>
    [System.Flags]
    public enum TV_LabelLines
    {
        PilotName = 1,
        CallsignAndType = 1 << 1,
        IndicatedAirspeed = 1 << 2,
        CalibratedAirspeed = 1 << 3,
        TrueAirspeed = 1 << 4,
        Mach = 1 << 5,
        VerticalSpeed = 1 << 6,
        AngleOfAttack = 1 << 7,
        GForce = 1 << 8,
        TurnRate = 1 << 9,
        TurnRadius = 1 << 10,
        KineticEnergy = 1 << 11,
        PotentialEnergy = 1 << 12,
        SpecificEnergy = 1 << 13,
        BanditDistance = 1 << 14,
        FuelPercent = 1 << 18,
        Health = 1 << 19,
        FuelPounds = 1 << 20,
        Altitude = 1 << 21,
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
