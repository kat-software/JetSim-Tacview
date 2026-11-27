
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
