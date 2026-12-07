namespace TrueTally.Api.Hosting;

public sealed record ParsedTaskCommand(
    bool IsTaskMode,
    bool IsValid,
    string? TaskName,
    string[] TaskArguments,
    string[] HostArguments);

public static class TaskCommandParser
{
    private const string TaskFlag = "--task";
    private const string TaskPrefix = "--task=";

    public static ParsedTaskCommand Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var isTaskMode = false;
        var isValid = true;
        string? taskName = null;
        var taskArgs = new List<string>();
        var hostArgs = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.Equals(TaskFlag, StringComparison.OrdinalIgnoreCase))
            {
                if (isTaskMode)
                {
                    isValid = false;
                    continue;
                }

                isTaskMode = true;
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    var candidate = args[++i].Trim();
                    if (string.IsNullOrEmpty(candidate))
                    {
                        isValid = false;
                    }
                    else
                    {
                        taskName = candidate;
                    }
                }
                else
                {
                    isValid = false;
                }

                continue;
            }

            if (arg.StartsWith(TaskPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (isTaskMode)
                {
                    isValid = false;
                    continue;
                }

                isTaskMode = true;
                var candidate = arg[TaskPrefix.Length..].Trim();
                if (string.IsNullOrEmpty(candidate))
                {
                    isValid = false;
                }
                else
                {
                    taskName = candidate;
                }

                continue;
            }

            if (IsHostKeyValueArg(arg, args, i, out var nextValue))
            {
                hostArgs.Add(arg);
                if (nextValue is not null)
                {
                    hostArgs.Add(nextValue);
                    i++;
                }

                continue;
            }

            taskArgs.Add(arg);
        }

        return new ParsedTaskCommand(
            IsTaskMode: isTaskMode,
            IsValid: !isTaskMode || (isValid && !string.IsNullOrWhiteSpace(taskName)),
            TaskName: taskName,
            TaskArguments: [.. taskArgs],
            HostArguments: [.. hostArgs]);
    }

    private static bool IsHostKeyValueArg(string arg, string[] allArgs, int index, out string? consumedValue)
    {
        consumedValue = null;
        if (!arg.StartsWith("--", StringComparison.Ordinal))
        {
            return false;
        }

        if (arg.Contains('=', StringComparison.Ordinal))
        {
            return arg.StartsWith("--environment=", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--contentRoot=", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--TrueTally:", StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith("--ConnectionStrings:", StringComparison.OrdinalIgnoreCase);
        }

        var isHostKey = arg.Equals("--environment", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("--contentRoot", StringComparison.OrdinalIgnoreCase)
            || arg.StartsWith("--TrueTally:", StringComparison.OrdinalIgnoreCase)
            || arg.StartsWith("--ConnectionStrings:", StringComparison.OrdinalIgnoreCase);

        if (isHostKey && index + 1 < allArgs.Length)
        {
            consumedValue = allArgs[index + 1];
            return true;
        }

        return false;
    }
}
