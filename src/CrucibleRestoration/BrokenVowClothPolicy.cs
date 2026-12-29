using System;
using System.Collections.Generic;

namespace CrucibleRestoration
{
    internal static class BrokenVowClothPolicy
    {
        internal const int MaxTicks = 120;
        [Flags]
        internal enum Part { None = 0, Plates = 1, Fabric = 2 }

        internal static Part Identify(string node, string root, bool owner) => (node, root, owner) switch
        {
            ("MoonCloth", "root_JNT", true) => Part.Plates,
            ("body_MDL", "spineC1_mainJoint1_JNT", true) => Part.Fabric,
            _ => Part.None
        };

        internal struct ResetWindow
        {
            private int _ticks;
            private Part _doneParts;
            private HashSet<(IntPtr Component, int SimulationId)> _doneSims;

            internal bool Pending => _ticks < MaxTicks && _doneParts != (Part.Plates | Part.Fabric);

            // Advance the bounded readiness window only when the cloth registry is initialized
            // and exposes at least one valid simulation ID.
            internal bool Tick(bool hasPoseAndReadyRegistry)
            {
                if (!Pending || !hasPoseAndReadyRegistry) return false;
                ++_ticks;
                return true;
            }

            internal bool Needs(Part part, IntPtr component, int simulationId)
            {
                if (part == Part.None || component == IntPtr.Zero || simulationId < 0) return false;
                return _doneSims == null || !_doneSims.Contains((component, simulationId));
            }

            internal void Applied(Part part, IntPtr component, int simulationId)
            {
                if (part == Part.None || component == IntPtr.Zero || simulationId < 0) return;
                (_doneSims ??= new HashSet<(IntPtr, int)>()).Add((component, simulationId));
                _doneParts |= part;
            }
        }
    }
}
