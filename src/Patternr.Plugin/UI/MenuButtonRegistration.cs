using System;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.MenuButtons;
using Zenject;

namespace Patternr.UI
{
    /// <summary>The "Patternr" button among the mod buttons on the main menu's left.</summary>
    internal sealed class MenuButtonRegistration : IInitializable, IDisposable
    {
        private readonly MenuButtons _menuButtons;
        private readonly MainFlowCoordinator _mainFlowCoordinator;
        private readonly PatternrFlowCoordinator _flowCoordinator;
        private readonly MenuButton _button;

        public MenuButtonRegistration(MenuButtons menuButtons, MainFlowCoordinator mainFlowCoordinator, PatternrFlowCoordinator flowCoordinator)
        {
            _menuButtons = menuButtons;
            _mainFlowCoordinator = mainFlowCoordinator;
            _flowCoordinator = flowCoordinator;
            _button = new MenuButton("Patternr", "Find installed maps that play a note pattern", Present);
        }

        public void Initialize() => _menuButtons.RegisterButton(_button);

        public void Dispose() => _menuButtons.UnregisterButton(_button);

        private void Present() => _mainFlowCoordinator.PresentFlowCoordinator(_flowCoordinator);
    }
}
