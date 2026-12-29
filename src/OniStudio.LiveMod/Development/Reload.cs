using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

// Compiled only with -Development. No RPC accepts a path, source or bytes.
// Bind between requests so an in-flight order never changes implementation.
internal static partial class Bridge
{
    static partial void CheckForUpdate()
    {
        Development = true;
        string path = Path.Combine(folder, "next-actions.dll");
        if (!File.Exists(path)) return;
        string candidate = Path.Combine(folder, "attempt-" + Guid.NewGuid().ToString("N") + ".dll");
        File.Move(path, candidate);
        try
        {
            var assembly = Assembly.Load(File.ReadAllBytes(candidate));
            var type = assembly.GetType("OniStudio.Live.Actions", true);
            var method = type.GetMethod("Execute", BindingFlags.NonPublic | BindingFlags.Static);
            var action = (Func<Game, string, JObject, string, object>)Delegate.CreateDelegate(
                typeof(Func<Game, string, JObject, string, object>), method);
            var version = assembly.GetName().Name;
            PublishCapabilities(assembly);
            execute = action;
            ActionVersion = version;
            LiveEvents.Add("actions_updated", new { version });
        }
        catch (Exception ex)
        {
            LiveEvents.Add("actions_rejected", new { error = ex.GetBaseException().Message });
            throw;
        }
        finally { File.Delete(candidate); }
    }
}
