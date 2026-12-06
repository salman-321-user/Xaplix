namespace Xaplix.Core;

/// <summary>Implemented by page view models that want to know when their page is shown or hidden.</summary>
public interface IActivatable
{
    /// <summary>The page was opened.</summary>
    void OnActivated();

    /// <summary>The page was left, or the window was minimised. Stop any background work.</summary>
    void OnDeactivated()
    {
    }
}
