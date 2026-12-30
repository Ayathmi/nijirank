using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Tracking;

namespace Nijirank.Rendering
{
    public interface IAvatarRenderer : IDisposable
    {
        UniTask LoadAsync(string modelPath, CancellationToken cancellationToken);

        // Consume synchronously. A source may reuse the frame on the next tick.
        void Apply(FaceFrame frame, float deltaTime);
    }
}
