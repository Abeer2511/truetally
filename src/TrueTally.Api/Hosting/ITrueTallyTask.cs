namespace TrueTally.Api.Hosting;

/// <summary>
/// Admin or maintenance subcommand executed via <c>--task &lt;name&gt;</c> without starting Kestrel.
/// </summary>
public interface ITrueTallyTask
{
    string Name { get; }

    Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken);
}
