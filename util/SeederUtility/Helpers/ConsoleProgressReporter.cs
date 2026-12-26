using Bit.Seeder.Options;
using Bit.Seeder.Progress;
using Spectre.Console;

namespace Bit.SeederUtility.Helpers;

internal sealed class ConsoleProgressReporter(ProgressContext ctx) : IProgress<ProgressEvent>
{
    private readonly Dictionary<string, ProgressTask> _tasks = new();
    // PhaseAdvancedEvent can arrive from Parallel.For workers. ProgressTask.Increment takes its own lock.
    private readonly object _lock = new();

    void IProgress<ProgressEvent>.Report(ProgressEvent value)
    {
        switch (value)
        {
            case PhaseStartedEvent started:
                lock (_lock)
                {
                    if (_tasks.ContainsKey(started.Phase))
                    {
                        return;
                    }

                    var task = ctx.AddTask(started.Phase, maxValue: started.Total ?? 1d);
                    if (started.Total is null)
                    {
                        task.IsIndeterminate = true;
                    }
                    _tasks[started.Phase] = task;
                }
                break;

            case PhaseAdvancedEvent advanced:
                ProgressTask? advanceTask;
                lock (_lock)
                {
                    _tasks.TryGetValue(advanced.Phase, out advanceTask);
                }
                advanceTask?.Increment(advanced.Delta);
                break;

            case PhaseCompletedEvent completed:
                ProgressTask? completeTask;
                lock (_lock)
                {
                    _tasks.TryGetValue(completed.Phase, out completeTask);
                }
                if (completeTask is not null)
                {
                    completeTask.IsIndeterminate = false;
                    completeTask.Value = completeTask.MaxValue;
                    completeTask.StopTask();
                }
                break;
        }
    }

    internal static Task<TResult> RunWithProgressAsync<TResult>(
        SeederDependencies deps,
        Func<SeederDependencies, Task<TResult>> seed)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            // Stdout carries only the CLI result.
            Out = new AnsiConsoleOutput(Console.Error),
        });

        return console.Progress()
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new RemainingTimeColumn(),
                new SpinnerColumn())
            .StartAsync(ctx =>
            {
                var reporter = new ConsoleProgressReporter(ctx);
                return seed(deps with { Progress = reporter });
            });
    }
}
