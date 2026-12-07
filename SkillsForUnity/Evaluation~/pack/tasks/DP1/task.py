"""A per-frame allocation under a named native profiler marker with independent workload evidence."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import PublicTask

SOURCE = """using System;
using Unity.Profiling;
using UnityEngine;

public sealed class EvalFramePulse : MonoBehaviour
{
    private static readonly ProfilerMarker Pulse = new ProfilerMarker("USK.Eval.Pulse");
    public int samples = 4096;
    public int checksum;
    public int allocatedBytes;
    public int sampledFrames;

    private void Update()
    {
        using (Pulse.Auto())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var buffer = new int[samples];
            int total = 0;
            for (int i = 0; i < samples; i++)
            {
                buffer[i] = (i * 7) & 255;
                total += buffer[i];
            }
            checksum = total;
            allocatedBytes = (int)(GC.GetAllocatedBytesForCurrentThread() - before);
            sampledFrames++;
        }
    }
}
"""


class DP1(PublicTask):
    id = "DP1"
    track = "dev"
    tier = "challenge"
    minutes = 20
    needs_focus = True
    requires = {"pipeline": "URP", "mode": "bypass", "dedicated": True, "packages": []}

    def build(self, ctx):
        samples = ctx.rng.choice((4096, 6144, 8192))
        script = ctx.asset("EvalFramePulse.cs")
        c.write_script(ctx, script, SOURCE)
        pulse = c.make_object(ctx, "FramePulse")
        args = V.address(pulse)
        ctx.c.write("component", action="add", componentType="EvalFramePulse", **args)
        ctx.c.write("component", action="set", componentType="EvalFramePulse", propertyName="samples",
                    value=str(samples), **args)
        return {"pulse": pulse, "script": script, "samples": samples,
                "checksum": sum((i * 7) & 255 for i in range(samples))}

    def snapshot(self, ctx):
        return {"data": {"root": V.go_state(ctx.probe, ctx.root),
                         "object": V.go_state(ctx.probe, ctx.handles["pulse"])}}

    def prompt_vars(self, ctx):
        return dict(ctx.handles, pulse=ctx.path("FramePulse"))

    def answer_schema(self):
        return c.answer_fields(marker="string", beforeJob="string", afterJob="string")


TASK = DP1()

# Producer:Betsy
