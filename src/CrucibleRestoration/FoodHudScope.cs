using System;

namespace CrucibleRestoration
{
    // WheelAllowed asks CanUseFoodBag first, then checks IsPlayerInActiveRun
    // itself. Only the latter should see the ordinary, non-Crucible HUD.
    internal readonly struct FoodHudScope : IDisposable
    {
        [ThreadStatic] private static bool _hideActiveRun;
        private readonly bool _previous;
        private readonly bool _entered;

        private FoodHudScope(bool hideActiveRun)
        {
            _previous = _hideActiveRun;
            _entered = true;
            _hideActiveRun = hideActiveRun;
        }

        internal static bool HideActiveRun => _hideActiveRun;
        internal static FoodHudScope ShowFood() => new(true);
        internal static FoodHudScope ReadGameplay() => new(false);

        public void Dispose()
        {
            // A skipped Harmony prefix leaves the finalizer a default scope.
            if (_entered) _hideActiveRun = _previous;
        }
    }
}
