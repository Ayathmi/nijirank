using System.Threading;
using UnityEngine;

namespace Nijirank.UI
{
    public enum ViewState { New, Preparing, Entering, Active, Covered, Exiting, Closed }

    public interface IUIView
    {
        RectTransform Rect { get; }
        ViewState State { get; }
        CancellationToken Lifetime { get; }
        bool CanInteract { get; }
    }
}
