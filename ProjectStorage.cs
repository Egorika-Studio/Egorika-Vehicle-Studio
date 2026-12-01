using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace SentinelViewer
{
    static class ProjectStorage
    {
        // ReplaceFile can lose a race with a reader after opening the old file
        // (ERROR_UNABLE_TO_REMOVE_REPLACED). In these cases both names are intact.
        // Retry that atomic operation; never delete the destination as a fallback.
        internal static int Commit(string candidate, string destination)
        {
            var elapsed = Stopwatch.StartNew();
            int retries = 0;
            while (true)
            {
                try
                {
                    if (File.Exists(destination)) File.Replace(candidate, destination, destination + ".bak");
                    else File.Move(candidate, destination);
                    return retries;
                }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if ((code != 32 && code != 33 && code != 1175) || elapsed.ElapsedMilliseconds >= 3000)
                    { ex.Data["ProjectCommitRetries"] = retries; throw; }
                    int delay = Math.Min(400, 50 << Math.Min(retries, 3));
                    retries++;
                    Thread.Sleep(Math.Min(delay, Math.Max(1, 3000 - (int)elapsed.ElapsedMilliseconds)));
                }
            }
        }
    }
}
