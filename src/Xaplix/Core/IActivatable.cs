namespace Xaplix.Core;

/// <summary>Implemented by page view models that want to know when their page is opened.</summary>
public interface IActivatable
{
    void OnActivated();
}
