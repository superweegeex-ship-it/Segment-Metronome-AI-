using System;
using LiveSplit.Model;
using LiveSplit.UI.Components;

[assembly: ComponentFactory(typeof(SegmentMetronome.SegmentMetronomeFactory))]

namespace SegmentMetronome
{
    public sealed class SegmentMetronomeFactory : IComponentFactory
    {
        public string ComponentName => "Segment Metronome";
        public string Description => "Starts a metronome at a chosen time within a chosen segment.";
        public ComponentCategory Category => ComponentCategory.Control;
        public string UpdateName => ComponentName;
        public string XMLURL => throw new NotSupportedException();
        public string UpdateURL => throw new NotSupportedException();
        public Version Version => new Version(1, 0, 0);
        public IComponent Create(LiveSplitState state) => new SegmentMetronomeComponent(state);
    }
}
