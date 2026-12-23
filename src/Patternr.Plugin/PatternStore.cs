using System.IO;
using IPA.Utilities;
using Patternr.Core.Library;

namespace Patternr
{
    /// <summary>The player's named patterns in <c>UserData/Patternr/patterns.json</c>.</summary>
    internal sealed class PatternStore
    {
        private static readonly string FilePath = Path.Combine(UnityGame.UserDataPath, "Patternr", "patterns.json");

        public PatternStore()
        {
            try
            {
                Patterns = SavedPatterns.Load(FilePath);
            }
            catch (InvalidDataException e)
            {
                // Keep the damaged file for the player to look at; saving would overwrite it.
                var kept = FilePath + ".bad";
                File.Delete(kept);
                File.Move(FilePath, kept);
                Plugin.Log.Warn($"{e.Message} Moved it to {kept} and started without saved patterns.");
                Patterns = SavedPatterns.Empty();
            }
        }

        public SavedPatterns Patterns { get; }

        public void Save() => Patterns.Save(FilePath);
    }
}
