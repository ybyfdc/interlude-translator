using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Translumo.Infrastructure.Constants;
using Translumo.Infrastructure.Exceptions;

namespace Translumo.Infrastructure.Python;

public static class PythonProvider
{
	private const int PYTH_COMMAND_TIMEOUT_MS = 1600000;

	public static async Task<bool> ModuleIsInstalledAsync(string moduleName)
	{
		try
		{
			using PythonCommand command = PythonCommand.Create(token: new CancellationTokenSource(1600000).Token, command: "-c \"import " + moduleName + "\"");
			return !(await command.TryGetResult()).HasError;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			throw new PythonAccessException("Unable to run python", ex2);
		}
	}

	public static async Task InstallModuleAsync(string moduleName, bool forceReinstall = false)
	{
		await TryInstallPipAsync();
		CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(1600000);
		string commandStr = "install --no-cache-dir --no-warn-script-location " + moduleName;
		if (forceReinstall)
		{
			commandStr += " --force-reinstall";
		}
		using PythonCommand command = PythonCommand.CreatePip(commandStr, cancellationTokenSource.Token);
		PythonCommandResult result = await command.TryGetResult();
		if (result.HasError)
		{
			throw new PythonAccessException("Failed to install module: '" + result.ErrorOutput + "'");
		}
	}

	public static async Task TryInstallPipAsync()
	{
		if (PipIsInstalled())
		{
			return;
		}
		CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(1600000);
		using PythonCommand command = PythonCommand.Create("get-pip.py", cancellationTokenSource.Token);
		PythonCommandResult result = await command.TryGetResult();
		if (result.HasError)
		{
			throw new PythonAccessException("Failed to instal pip: '" + result.ErrorOutput + "'");
		}
	}

	public static bool PipIsInstalled()
	{
		return File.Exists(Global.PipPath);
	}
}
