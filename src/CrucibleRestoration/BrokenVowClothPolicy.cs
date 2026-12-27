namespace CrucibleRestoration
{
    internal static class BrokenVowClothPolicy
    {
        internal const int MaxTicks = 120;
        [System.Flags]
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
            private Part _done;
            internal bool Pending => _ticks < MaxTicks && _done != (Part.Plates | Part.Fabric);
            internal bool Tick(bool hasPose)
            {
                if (!Pending || !hasPose) return false;
                ++_ticks;
                return true;
            }
            internal bool Needs(Part part) => part != Part.None && (_done & part) == 0;
            internal void Applied(Part part) => _done |= part;
        }
    }
}
