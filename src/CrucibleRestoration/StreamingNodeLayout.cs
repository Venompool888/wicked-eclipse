using System;

namespace CrucibleRestoration
{
    // The managed projection lacks native tail padding. Publish this layout
    // only after every field used by a streaming snapshot has been verified.
    internal sealed class StreamingNodeLayout
    {
        internal readonly int Stride;
        internal readonly int Status;
        internal readonly int TransitionStatus;
        internal readonly int HasPendingForcedReintegrationRequest;
        internal readonly int IntegratedNuggetGuid;
        internal readonly int NuggetRefreshState;
        internal readonly int PendingIntegration;
        internal readonly int PendingDeIntegration;
        internal readonly int PendingReintegration;
        internal readonly int ScheduledReintegration;

        internal StreamingNodeLayout(int stride, Func<string, int> readOffset)
        {
            if (stride != 192)
                throw new InvalidOperationException($"Unexpected native StreamingNodeState stride: {stride}.");
            Stride = stride;
            Status = Require(nameof(Status), 0);
            TransitionStatus = Require(nameof(TransitionStatus), 4);
            HasPendingForcedReintegrationRequest = Require(nameof(HasPendingForcedReintegrationRequest), 35);
            IntegratedNuggetGuid = Require(nameof(IntegratedNuggetGuid), 48);
            NuggetRefreshState = Require(nameof(NuggetRefreshState), 60);
            PendingIntegration = Require(nameof(PendingIntegration), 65);
            PendingDeIntegration = Require(nameof(PendingDeIntegration), 66);
            PendingReintegration = Require(nameof(PendingReintegration), 68);
            ScheduledReintegration = Require(nameof(ScheduledReintegration), 69);

            int Require(string field, int expected)
            {
                int actual = readOffset(field);
                if (actual != expected)
                    throw new InvalidOperationException(
                        $"Unexpected StreamingNodeState.{field} unboxed offset: {actual} (expected {expected}).");
                return actual;
            }
        }
    }
}
