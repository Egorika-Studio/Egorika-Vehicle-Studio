namespace SentinelViewer
{
    // Only migrate editor kinds saved by older experimental projects.
    static class ReleaseFeatures
    {
        internal static bool EditorAvailable(string kind) { return kind != "lights" && kind != "lightsXml"; }
        internal static string Editor(string kind) { return kind == "lights" ? "variations" : kind == "lightsXml" ? "variationsXml" : kind; }
    }
}
