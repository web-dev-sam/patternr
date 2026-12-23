namespace Patternr.Core.Maps
{
    // Not "BeatmapDifficulty": the plugin compiles these sources next to the game's global type of
    // that name, which C# prefers over one imported by a using directive.
    public enum Characteristic : byte
    {
        /// <summary>A characteristic a mod adds.</summary>
        Other = 0,
        Standard,
        OneSaber,
        NoArrows,
        Degree360,
        Degree90,
        Lawless,
        Lightshow,
        Legacy,
    }

    public enum Difficulty : byte
    {
        Other = 0,
        Easy,
        Normal,
        Hard,
        Expert,
        ExpertPlus,
    }

    public static class BeatmapLabels
    {
        /// <summary>The characteristic an info file names, for example <c>360Degree</c>.</summary>
        public static Characteristic ParseCharacteristic(string name) => name switch
        {
            "Standard" => Characteristic.Standard,
            "OneSaber" => Characteristic.OneSaber,
            "NoArrows" => Characteristic.NoArrows,
            "360Degree" => Characteristic.Degree360,
            "90Degree" => Characteristic.Degree90,
            "Lawless" => Characteristic.Lawless,
            "Lightshow" => Characteristic.Lightshow,
            "Legacy" => Characteristic.Legacy,
            _ => Characteristic.Other,
        };

        public static Difficulty ParseDifficulty(string name) => name switch
        {
            "Easy" => Difficulty.Easy,
            "Normal" => Difficulty.Normal,
            "Hard" => Difficulty.Hard,
            "Expert" => Difficulty.Expert,
            "ExpertPlus" => Difficulty.ExpertPlus,
            _ => Difficulty.Other,
        };
    }
}
