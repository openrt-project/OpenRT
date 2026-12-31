using System.Numerics;
using OpenRT.UI.Kit;

namespace OpenRT.Input
{
    /// <summary>
    /// The pointer side of the volume control: the top layer of the stack, open only while the control is shown and taking the
    /// pointer only over its card, so everything else reaches the screens below as if it were not there. Pointing at a meter
    /// selects it, a press on the mute button toggles the mute, and any other press on the card is kept from the screen under
    /// it. It takes no keys and no focus: Esc and the arrows are the screens', and the shortcuts and the wheel are in
    /// <see cref="RootShortcutsLayer"/>.
    /// </summary>
    public sealed class VolumeControlInputLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public VolumeControlInputLayer(IGameInputHost host)
        {
            this.host = host;
        }

        public override bool IsOpen => host.Volume.Visible;

        public override bool Contains(Vector2 point) => host.VolumeHitAt(point).Kind != VolumeHitKind.Outside;

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            var hit = host.VolumeHitAt(point);
            host.Volume.PointerMoved(hit.Kind != VolumeHitKind.Outside, hit.Kind == VolumeHitKind.Meter ? hit.Meter : null, (long)timestampMs);
            return hit.Kind != VolumeHitKind.Outside;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            var hit = host.VolumeHitAt(point);
            if (hit.Kind == VolumeHitKind.Outside) return false;
            host.Volume.Pressed((long)timestampMs);
            if (hit.Kind == VolumeHitKind.Mute)
            {
                host.Volume.ToggleMute((long)timestampMs);
                MenuClick.Ask();
            }
            return true;
        }
    }
}
