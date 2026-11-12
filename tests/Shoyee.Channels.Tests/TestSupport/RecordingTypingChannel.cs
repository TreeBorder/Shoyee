using Shoyee.Contracts.Abstractions;
using Shoyee.Contracts.Domain;

namespace Shoyee.Channels.Tests.TestSupport;

/// <summary>记录 typing 起停次数的假渠道（同时是适配器，供 TypingIndicator 按 Lane 查找）。</summary>
internal sealed class RecordingTypingChannel : IChannelAdapter, ITypingChannel
{
    private readonly Lock _gate = new();
    private readonly List<string> _starts = [];
    private readonly List<string> _stops = [];

    public RecordingTypingChannel(string laneId) => LaneId = laneId;

    public string LaneId { get; }

    public ChannelConnectionState State => ChannelConnectionState.Connected;

    public string? LastError => null;

    public int StartCount
    {
        get
        {
            lock (_gate)
            {
                return _starts.Count;
            }
        }
    }

    public int StopCount
    {
        get
        {
            lock (_gate)
            {
                return _stops.Count;
            }
        }
    }

    public IReadOnlyList<string> Starts
    {
        get
        {
            lock (_gate)
            {
                return _starts.ToList();
            }
        }
    }

    public IReadOnlyList<string> Stops
    {
        get
        {
            lock (_gate)
            {
                return _stops.ToList();
            }
        }
    }

    public Task RunAsync(IInboundSink sink, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SendTypingAsync(string target, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _starts.Add(target);
        }

        return Task.CompletedTask;
    }

    public Task StopTypingAsync(string target, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _stops.Add(target);
        }

        return Task.CompletedTask;
    }

    /// <summary>等至少 <paramref name="count"/> 次 start（测试用，带超时）。</summary>
    public async Task<bool> WaitForStartsAsync(int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (StartCount >= count)
            {
                return true;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        return StartCount >= count;
    }
}
