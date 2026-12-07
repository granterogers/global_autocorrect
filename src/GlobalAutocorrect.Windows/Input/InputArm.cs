namespace GlobalAutocorrect.Windows.Input;

/// <summary>
/// A one-shot permission the hook checks synchronously: "if the very next key is Tab, take it" (7.4).
/// Armed at a key sequence number; any other key, click or caret move in between makes it stale.
/// </summary>
public sealed class InputArm
{
    private long _armedAtSeq = -1;

    public void ArmAt(long seq) => Interlocked.Exchange(ref _armedAtSeq, seq);
    public void Disarm() => Interlocked.Exchange(ref _armedAtSeq, -1);
    public bool IsArmed => Interlocked.Read(ref _armedAtSeq) >= 0;

    /// <summary>True (and disarms) only if armed at exactly <paramref name="previousSeq"/>, i.e. nothing happened since.</summary>
    public bool TryConsume(long previousSeq)
    {
        if (previousSeq >= 0 && Interlocked.CompareExchange(ref _armedAtSeq, -1, previousSeq) == previousSeq) return true;
        Interlocked.Exchange(ref _missArmed, Interlocked.Read(ref _armedAtSeq));
        Interlocked.Exchange(ref _missPrev, previousSeq);
        return false;
    }

    /// <summary>D221: like <see cref="TryConsume"/>, but a key that isn't Tab: not recorded as a missed Tab.</summary>
    public bool TryConsumeFor(long previousSeq) =>
        previousSeq >= 0 && Interlocked.CompareExchange(ref _armedAtSeq, -1, previousSeq) == previousSeq;

    private long _missArmed = -2, _missPrev = -2;

    /// <summary>D219: the last Tab that wasn't taken: where the arm was (-1: not armed) and the key before the Tab. Numbers
    /// only, for the screen tests' log; read once.</summary>
    public (long Armed, long Prev)? TakeMiss()
    {
        long a = Interlocked.Exchange(ref _missArmed, -2), p = Interlocked.Exchange(ref _missPrev, -2);
        return a == -2 ? null : (a, p);
    }
}
