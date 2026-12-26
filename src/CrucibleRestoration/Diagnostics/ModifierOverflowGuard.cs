namespace CrucibleRestoration.Diagnostics
{
    // AddModifier has already declined a new instance. Only coalesce its repeated
    // diagnostic, never change the simulation result or the game's error budget.
    internal sealed class ModifierOverflowGuard
    {
        private const string Full = "Tried to add more than 81 modifiers! The last modifier will be ignored!";
        private readonly object _gate = new();
        private bool _active, _seen;
        private long _nextReport;
        private int _duplicates;

        // May run on a simulation worker. Do not query a frame or call a logger here.
        internal bool Forward(string message)
        {
            if (message != Full) return true;
            lock (_gate)
            {
                if (!_active) return true;
                if (!_seen)
                {
                    _seen = true;
                    return true;
                }
                _duplicates++;
                return false;
            }
        }

        // Main thread only. Report totals locally, including a partial window on exit.
        internal int Update(long playlist, long now)
        {
            lock (_gate)
            {
                bool active = playlist == CoopTrialPolicy.FirstPlaylist;
                if (_active == active && now < _nextReport) return 0;
                _active = active;
                if (!active) _seen = false;
                _nextReport = now + 5000;
                int count = _duplicates;
                _duplicates = 0;
                return count;
            }
        }
    }
}
