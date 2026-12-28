using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using OpenRT.Localization;

namespace OpenRT.Tests.Localization
{
    /// <summary>The culture of the system's times in a program of its own, because a running one has read its settings already.</summary>
    [TestFixture]
    [PlatformAttribute(Include = "Linux")]
    public class TimeCultureTests
    {
        private const string Program = """
            var culture = System.Reflection.Assembly.LoadFrom(args[0]).GetType("OpenRT.Localization.TimeCulture", true).GetMethod("OfSystem").Invoke(null, null);
            System.Console.Write(((System.Globalization.CultureInfo)culture).Name);
            """;

        [TestCase("en_US.UTF-8", "de_DE.UTF-8", "de-DE", Description = "English words, German times")]
        [TestCase("de_DE.UTF-8", "en_US.UTF-8", "en-US", Description = "German words, American times")]
        [TestCase("de_DE.UTF-8", null, "de-DE")]
        public void TheTimesAreThoseTheDesktopIsSetTo(string words, string? times, string expected)
        {
            string folder = Directory.CreateTempSubdirectory("openrt-times-").FullName;
            try
            {
                string program = Path.Combine(folder, "times.dll");
                var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                    .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
                    .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));
                var made = CSharpCompilation.Create("times", new[] { CSharpSyntaxTree.ParseText(Program) }, framework,
                    new CSharpCompilationOptions(OutputKind.ConsoleApplication)).Emit(program);
                Assert.That(made.Success, Is.True, string.Join("\n", made.Diagnostics));
                File.WriteAllText(Path.Combine(folder, "times.runtimeconfig.json"),
                    "{\"runtimeOptions\":{\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"" + Environment.Version.ToString(3) + "\"}}}");

                var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
                {
                    ArgumentList = { program, typeof(TimeCulture).Assembly.Location },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                foreach (string name in new[] { "LC_ALL", "LC_MESSAGES", "LC_TIME", "LANGUAGE" }) start.Environment.Remove(name);
                start.Environment["LANG"] = words;
                if (times != null) start.Environment["LC_TIME"] = times;
                using var process = Process.Start(start)!;
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                HangGuard.Wait("the other program to end", output, errors, process.WaitForExitAsync());

                Assert.That(process.ExitCode, Is.Zero, errors.Result);
                Assert.That(output.Result, Is.EqualTo(expected));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
