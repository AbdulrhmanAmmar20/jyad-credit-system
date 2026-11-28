using System.Threading.Channels;

namespace CreditSystem.Infrastructure.Tasks;

// In-memory hand-off from the request that started a task to the worker that runs it.
// Losing its contents on a crash is acceptable: the database already records the task
// as Running, and the reaper fails it once its lease runs out.
public sealed class TaskExecutionQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<Guid> Reader => _channel.Reader;

    public void Enqueue(Guid taskId)
    {
        if (!_channel.Writer.TryWrite(taskId))
        {
            throw new InvalidOperationException("Task execution queue is closed.");
        }
    }
}
