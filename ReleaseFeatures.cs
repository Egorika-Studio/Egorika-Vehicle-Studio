using System.Linq;
namespace SentinelViewer
{
    // Only migrate editor kinds saved by older experimental projects.
    static class ReleaseFeatures
    {
        internal static bool EditorAvailable(string kind) { return Viewer.AreaKinds.Contains(kind); }
        internal static string Editor(string kind) { return kind == null || kind.Trim().Length == 0 ? null : kind == "lights" ? "variations" : kind == "lightsXml" ? "variationsXml" : EditorAvailable(kind) ? kind : "viewport"; }
    }
}
