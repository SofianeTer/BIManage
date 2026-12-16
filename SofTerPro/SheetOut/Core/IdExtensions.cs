using Autodesk.Revit.DB;

namespace SofTerPro.Core
{
    /// <summary>Version-neutral ElementId to int (IntegerValue is obsolete from Revit 2024).</summary>
    public static class IdExtensions
    {
        public static int IntId(this ElementId id)
        {
#if REVIT2024_OR_GREATER
            return (int)id.Value;
#else
            return id.IntegerValue;
#endif
        }
    }
}
