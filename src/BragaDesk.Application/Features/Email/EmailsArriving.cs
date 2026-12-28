namespace BragaDesk.Application.Features.Email;

/// <summary>
/// Messages that arrived and are still being checked, before they are saved as "Sending". Whoever asks about one in that moment
/// (the page was loaded again) waits for the outcome of the checks: "it was not sent" would be wrong. In memory is enough: when
/// the program stops here, the message was not saved, and it is not sent.
/// </summary>
public sealed class EmailsArriving
{
    private readonly Dictionary<(Guid UserId, Guid Key), (TaskCompletionSource Settled, int Count)> _arriving = [];

    /// <summary>Until this is disposed (more than once is fine) the message is on its way to being saved or refused.</summary>
    public IDisposable Begin(Guid userId, Guid key)
    {
        lock (_arriving)
        {
            var (settled, count) = _arriving.GetValueOrDefault((userId, key), (new(TaskCreationOptions.RunContinuationsAsynchronously), 0));
            _arriving[(userId, key)] = (settled, count + 1);
        }

        return new Arrival(this, (userId, key));
    }

    public Task SettledAsync(Guid userId, Guid key, CancellationToken ct)
    {
        lock (_arriving)
        {
            return _arriving.TryGetValue((userId, key), out var arriving) ? arriving.Settled.Task.WaitAsync(ct) : Task.CompletedTask;
        }
    }

    private void End((Guid, Guid) message)
    {
        lock (_arriving)
        {
            var (settled, count) = _arriving[message];
            if (count > 1)
            {
                _arriving[message] = (settled, count - 1);
                return;
            }

            _arriving.Remove(message);
            settled.SetResult();
        }
    }

    private sealed class Arrival(EmailsArriving all, (Guid, Guid) message) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
            {
                all.End(message);
            }
        }
    }
}
