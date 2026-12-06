namespace Translumo.Infrastructure.Python;

public struct PythonCommandResult
{
	public string Output { get; init; }

	public string ErrorOutput { get; init; }

	public bool HasError { get; init; }
}
