using SiraUtil.Zenject;
using Zenject;

namespace Patternr.UI
{
    /// <summary>The Patternr screen and its menu button, living as long as the main menu.</summary>
    internal sealed class MenuInstaller : Installer
    {
        public override void InstallBindings()
        {
            Container.Bind<PatternEditorViewController>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<SearchOptionsViewController>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<ResultsViewController>().FromNewComponentAsViewController().AsSingle();
            Container.Bind<PatternrFlowCoordinator>().FromNewComponentOnNewGameObject().AsSingle();
            Container.BindInterfacesTo<MenuButtonRegistration>().AsSingle();
        }
    }
}
