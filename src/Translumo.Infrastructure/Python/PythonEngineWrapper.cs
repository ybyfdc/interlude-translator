using System;
using System.IO;
using Python.Runtime;
using Translumo.Infrastructure.Constants;

namespace Translumo.Infrastructure.Python;

public class PythonEngineWrapper : IDisposable
{
	private static readonly object RuntimeLock = new object();

	private int _countUsage;

	public PyObject Import(string libName)
	{
		EnsureInitialized();
		return Py.Import(libName);
	}

	public void Execute(Action action)
	{
		Execute(() =>
		{
			action();
			return (object)null;
		});
	}

	public T Execute<T>(Func<T> func)
	{
		EnsureInitialized();
		using (Py.GIL())
		{
			return func();
		}
	}

	private void EnsureInitialized()
	{
		lock (RuntimeLock)
		{
			if (_countUsage <= 0)
			{
				throw new InvalidOperationException("EasyOCR 的 Python 组件尚未初始化，请先启用并初始化 EasyOCR。Windows OCR 无需此组件。");
			}
		}
	}

	public void Init()
	{
		lock (RuntimeLock)
		{
			if (_countUsage > 0)
			{
				_countUsage++;
				return;
			}
			string text = Path.Combine(Global.PythonPath, "python38.dll");
			if (!File.Exists(text))
			{
				throw new InvalidOperationException("EasyOCR 缺少 Python\\python38.dll，请恢复完整的 Python 文件夹，或继续使用 Windows OCR。");
			}
			try
			{
				if (!PythonEngine.IsInitialized)
				{
					Runtime.PythonDLL = text;
					PythonEngine.PythonHome = Global.PythonPath;
					PythonEngine.Initialize();
					PythonEngine.BeginAllowThreads();
				}
				_countUsage = 1;
			}
			catch (Exception innerException)
			{
				throw new InvalidOperationException("EasyOCR 的 Python 组件无法加载，请恢复完整的 Python 文件夹。Windows OCR 可以继续使用。", innerException);
			}
		}
	}

	public void Dispose()
	{
		lock (RuntimeLock)
		{
			if (_countUsage > 0)
			{
				_countUsage--;
			}
		}
	}
}
