using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

static class EngineBotModule
{
    const string SupportedServer = "1FDCFC0B2FF727D7A5897A4079A3E3EE9C0D518AE1F4AD4473E0BA2A437D9AAA";
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    internal static bool SupportsServer(string executable)
    {
        using (var stream = File.OpenRead(executable))
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "") == SupportedServer;
    }

    internal static void Install(string binaries)
    {
        Extract(binaries, "msimg32.dll");
        string module = Path.Combine(binaries, "HfdspEngine");
        foreach (string file in new[] { "Hfdsp.EngineProbe.dll", "Hfdsp.EngineProbe.deps.json", "Hfdsp.EngineProbe.runtimeconfig.json" })
            Extract(module, file);
    }

    static void Extract(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        string destination = Path.Combine(directory, name);
        string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("HFDSP.Engine." + name))
            {
                if (input == null) throw new IOException("Отсутствует встроенный модуль: " + name);
                using (var output = File.Create(staging)) input.CopyTo(output);
            }
            if (File.Exists(destination)) File.Replace(staging, destination, null);
            else File.Move(staging, destination);
        }
        finally { File.Delete(staging); }
    }

    internal static Dictionary<string, object> Request(string name, object packet)
    {
        using (var pipe = new NamedPipeClientStream(".", "HFDSP-Bots-" + name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            try { pipe.Connect(500); }
            catch (TimeoutException) { throw new IOException("Модуль болванчиков пока не отвечает."); }
            using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
            using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, true))
            {
                writer.WriteLine(Json.Serialize(packet));
                var response = reader.ReadLineAsync();
                if (!response.Wait(2100) || response.Result == null)
                    throw new IOException("Модуль болванчиков не подтвердил команду.");
                return Json.Deserialize<Dictionary<string, object>>(response.Result);
            }
        }
    }
}
