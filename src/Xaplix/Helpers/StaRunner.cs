namespace Xaplix.Helpers;

/// <summary>Runs code on its own STA thread, which some Windows shell objects need.</summary>
public static class StaRunner
{
    public static T? Run<T>(Func<T> work, int timeoutMs = 10_000)
    {
        T? result = default;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch
            {
                // Leave the default result.
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(timeoutMs);
        return result;
    }
}
