namespace Winqz.Services;

/// <summary>
/// Roblox only allows one window by checking a named mutex/event at startup.
/// Holding them ourselves first makes every new Roblox window think it is the only one.
/// If another program (another alt manager, or Roblox itself) already holds them, multi-instance
/// may still work, but the app reports it so you know why a second window might close the first.
/// </summary>
public sealed class MultiRoblox : IDisposable
{
    private Mutex? _mutex;
    private WaitHandle? _event;

    public bool IsActive { get; private set; }
    public string Status { get; private set; } = "Off";
    public bool HasWarning { get; private set; }

    public bool Enable()
    {
        if (IsActive) return true;
        var notes = new List<string>();

        try
        {
            _mutex = new Mutex(true, "ROBLOX_singletonMutex", out var createdNew);
            if (!createdNew) notes.Add("the Roblox lock was already taken by another program");
        }
        catch (Exception ex)
        {
            notes.Add("couldn't take the Roblox lock (" + ex.Message + ")");
        }

        try
        {
            _event = new EventWaitHandle(false, EventResetMode.ManualReset, "ROBLOX_singletonEvent");
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // Another tool created this name as a mutex instead of an event; it is already blocking Roblox's check.
            notes.Add("another alt manager is also running");
        }
        catch (Exception ex)
        {
            notes.Add("couldn't hold the Roblox event (" + ex.Message + ")");
        }

        IsActive = true;
        HasWarning = notes.Count > 0;
        Status = HasWarning
            ? "On, but " + string.Join(" and ", notes) + ". If a new window closes an old one, close all Roblox windows and restart Winqz."
            : "On";
        return !HasWarning;
    }

    public void Disable()
    {
        _mutex?.Dispose();
        _event?.Dispose();
        _mutex = null;
        _event = null;
        IsActive = false;
        HasWarning = false;
        Status = "Off";
    }

    public void Dispose() => Disable();
}
