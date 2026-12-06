using Translumo.Infrastructure.Python;
using Translumo.Infrastructure.Constants;

internal static class Program
{
    static void Main()
    {
        using var wrapper = new PythonEngineWrapper();
        Console.WriteLine("PASS Constructing the optional wrapper succeeds without a Python folder");
        var executed = false;
        ExpectFriendlyFailure(() => wrapper.Execute(() => executed = true), "尚未初始化");
        if (executed) throw new Exception("Uninitialized action executed");
        Console.WriteLine("PASS Uninitialized execution is rejected without loading Python");
        for (int attempt = 0; attempt < 2; attempt++) ExpectFriendlyFailure(wrapper.Init, "python38.dll");
        Console.WriteLine("PASS Missing Python reports a clear error and can be retried without native initializer poisoning");
        ExpectFriendlyFailure(() => wrapper.Execute(() => executed = true), "尚未初始化");
        Console.WriteLine("PASS Failed initialization never enables execution");
        wrapper.Dispose();
        Console.WriteLine("PASS Disposing an unused or failed optional runtime is safe");
        Console.WriteLine("5 optional-runtime regression checks passed; no Python native code was loaded.");
    }
    static void ExpectFriendlyFailure(Action action, string expected)
    {
        try { action(); throw new Exception("Expected friendly initialization error"); }
        catch (InvalidOperationException ex)
        {
            if (!ex.Message.Contains(expected) || ex.InnerException != null) throw;
        }
    }
}
namespace Translumo.Infrastructure.Constants
{
    public static class Global
    {
        public static string PythonPath => Path.Combine(AppContext.BaseDirectory, "intentionally-missing-python");
    }
}
