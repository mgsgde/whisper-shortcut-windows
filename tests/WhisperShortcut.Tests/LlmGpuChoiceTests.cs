using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class LlmGpuChoiceTests
{
    [Theory]
    [InlineData("Intel(R) UHD Graphics")]
    [InlineData("Intel(R) Graphics")]
    [InlineData("Intel(R) Iris(R) Xe Graphics")]
    [InlineData("Intel(R) UHD Graphics|Microsoft Remote Display Adapter")]
    public void IntegratedIntelOnly_PrefersCpu(string names) =>
        Assert.True(LlmGpuChoice.PrefersCpu(names.Split('|')));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060")]
    [InlineData("Intel(R) UHD Graphics|NVIDIA GeForce RTX 4060 Laptop GPU")]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU|Intel(R) UHD Graphics")]
    [InlineData("AMD Radeon(TM) Graphics")]
    [InlineData("Intel(R) UHD Graphics|AMD Radeon RX 7600")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics")]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)")]
    [InlineData("Qualcomm(R) Adreno(TM) X1-85 GPU")]
    [InlineData("Microsoft Hyper-V Video")]
    public void AnyOtherGpu_LeavesTheChoiceToLlama(string names) =>
        Assert.False(LlmGpuChoice.PrefersCpu(names.Split('|')));

    [Fact]
    public void UnknownAdapters_ChangeNothing() => Assert.False(LlmGpuChoice.PrefersCpu([]));
}
