using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class GpuSafetyPolicyTests
{
    [Theory]
    [InlineData("NVIDIA GeForce RTX 5070 Laptop GPU", @"PCI\VEN_10DE&DEV_28E0", GpuRole.Discrete)]
    [InlineData("AMD Radeon RX 7700S", @"PCI\VEN_1002&DEV_7480", GpuRole.Discrete)]
    [InlineData("Intel(R) Arc(TM) A770M Graphics", @"PCI\VEN_8086&DEV_5690", GpuRole.Discrete)]
    [InlineData("Intel(R) Arc(TM) Graphics", @"PCI\VEN_8086&DEV_7D55", GpuRole.Integrated)]
    [InlineData("Intel(R) UHD Graphics", @"PCI\VEN_8086&DEV_A7A0", GpuRole.Integrated)]
    [InlineData("AMD Radeon(TM) 890M Graphics", @"PCI\VEN_1002&DEV_150E", GpuRole.Integrated)]
    public void ClassifyRole_CorrectlyIdentifiesIntegratedAndDiscreteGpus(string name, string pnpId, GpuRole expected)
    {
        var role = GpuSafetyPolicy.ClassifyRole(name, pnpId);
        Assert.Equal(expected, role);
    }

    [Fact]
    public void EvaluateDisableDiscreteGpu_AllowsDisableWhenHealthyIgpuPresent()
    {
        var adapters = new List<GpuAdapterInfo>
        {
            new() { Name = "Intel(R) UHD Graphics", Role = GpuRole.Integrated, IsEnabled = true, IsPrimaryDisplayOutput = true },
            new() { Name = "NVIDIA GeForce RTX 5070 Laptop GPU", Role = GpuRole.Discrete, IsEnabled = true }
        };

        var validation = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);

        Assert.True(validation.CanDisable);
        Assert.Equal("NVIDIA GeForce RTX 5070 Laptop GPU", validation.TargetDiscreteGpu?.Name);
        Assert.Equal("Intel(R) UHD Graphics", validation.FallbackIntegratedGpu?.Name);
    }

    [Fact]
    public void EvaluateDisableDiscreteGpu_BlocksDisableWhenNoIgpuPresent_DiscreteMuxMode()
    {
        var adapters = new List<GpuAdapterInfo>
        {
            new() { Name = "NVIDIA GeForce RTX 5080 Laptop GPU", Role = GpuRole.Discrete, IsEnabled = true, IsPrimaryDisplayOutput = true }
        };

        var validation = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);

        Assert.False(validation.CanDisable);
        Assert.Contains("Discrete-Only MUX", validation.Reason);
    }

    [Fact]
    public void EvaluateDisableDiscreteGpu_BlocksDisableWhenIgpuIsDisabled()
    {
        var adapters = new List<GpuAdapterInfo>
        {
            new() { Name = "AMD Radeon(TM) Graphics", Role = GpuRole.Integrated, IsEnabled = false },
            new() { Name = "NVIDIA GeForce RTX 5060 Laptop GPU", Role = GpuRole.Discrete, IsEnabled = true }
        };

        var validation = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);

        Assert.False(validation.CanDisable);
        Assert.Contains("currently disabled", validation.Reason);
    }
}
