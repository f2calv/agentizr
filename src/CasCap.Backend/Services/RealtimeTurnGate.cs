namespace CasCap.Services;

/// <summary>Invalidates incomplete speech and continuations across a control boundary.</summary>
internal sealed class RealtimeTurnGate
{
    private readonly Lock _sync = new();
    private string? _speech;
    private bool _blocked = true;
    private bool _continuation;

    internal bool CanContinue
    {
        get { lock (_sync) return _continuation; }
    }

    internal void Suspend() => Apply(true);

    internal void Apply(bool blocked)
    {
        lock (_sync)
        {
            _blocked = blocked;
            _speech = null;
            _continuation = false;
        }
    }

    internal void Start(string id)
    {
        lock (_sync)
        {
            _speech = _blocked ? null : id;
            _continuation = false;
        }
    }

    internal bool Commit(string id)
    {
        lock (_sync)
        {
            if (_blocked || id != _speech)
                return false;
            _speech = null;
            _continuation = true;
            return true;
        }
    }
}
