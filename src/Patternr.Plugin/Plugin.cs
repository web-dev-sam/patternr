using IPA;
using SiraUtil.Zenject;
using IpaLogger = IPA.Logging.Logger;

namespace Patternr
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        internal static IpaLogger Log { get; private set; } = null!;

        [Init]
        public Plugin(IpaLogger logger, Zenjector zenjector)
        {
            Log = logger;
            zenjector.UseLogger(logger);
            zenjector.Install<AppInstaller>(Location.App);
            zenjector.Install<UI.MenuInstaller>(Location.Menu);
            Log.Info("Loaded.");
        }
    }
}
