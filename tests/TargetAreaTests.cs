using System.Numerics;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public sealed class TargetAreaTests
{
    [Test]
    public void ConcaveAreaPreservesNotchAndHeight()
    {
        Float3[] polygon = [new(0,0,100),new(100,0,100),new(100,40,100),new(40,40,100),new(40,100,100),new(0,100,100)];
        var area = new TargetArea(polygon);
        Assert.That(area.Distance(new(20,80,100)), Is.Zero.Within(.001));
        Assert.That(area.Distance(new(80,80,100)), Is.EqualTo(40).Within(.001));
        Assert.That(area.Distance(new(20,80,0)), Is.EqualTo(100).Within(.001));
        Assert.That(new TargetArea(polygon.Reverse().ToArray()).Distance(new(80,80,100)), Is.EqualTo(40).Within(.001));
    }

    [Test]
    public void SlopedRegionMeasuresDistanceToActual3DSurface()
    {
        var area = new TargetArea([new(0,0,0),new(100,0,100),new(0,100,0)]);
        Assert.That(area.Distance(new(25,25,25)), Is.Zero.Within(.001));
        Assert.That(area.Distance(new(25,25,35)), Is.EqualTo(MathF.Sqrt(50)).Within(.001));
    }

    [Test]
    public void CrossingOrDegenerateRegionsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new TargetArea([new(0,0,0),new(100,100,0),new(0,100,0),new(100,0,0)]));
        Assert.Throws<ArgumentException>(() => new TargetArea([new(0,0,0),new(100,0,0)]));
    }
}
