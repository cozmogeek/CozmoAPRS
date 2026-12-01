using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class DirectPacketFilterTests
{
    [Theory]
    [InlineData(false, false, false, true)]  // filter off → show digipeated
    [InlineData(false, false, true, true)]   // filter off → show direct
    [InlineData(true, false, true, true)]    // filter on → keep HeardDirect
    [InlineData(true, false, false, false)]  // filter on → hide digipeated-only
    [InlineData(true, true, false, true)]    // filter on → keep local TX
    [InlineData(true, true, true, true)]     // filter on → outgoing + direct
    public void PassesDirectPacketFilter(bool onlyDirect, bool outgoing, bool heardDirect, bool expected) =>
        Assert.Equal(expected, MainViewModel.PassesDirectPacketFilter(onlyDirect, outgoing, heardDirect));
}
