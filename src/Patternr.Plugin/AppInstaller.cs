using Zenject;

namespace Patternr
{
    /// <summary>Services that live as long as the game.</summary>
    internal sealed class AppInstaller : Installer
    {
        public override void InstallBindings()
        {
            Container.BindInterfacesAndSelfTo<MapLibrary>().AsSingle();
            Container.BindInterfacesAndSelfTo<MapSearch>().AsSingle();
            Container.Bind<PatternStore>().AsSingle();
#if DEBUG
            Container.BindInterfacesTo<SearchBenchmark>().AsSingle();
#endif
        }
    }
}
