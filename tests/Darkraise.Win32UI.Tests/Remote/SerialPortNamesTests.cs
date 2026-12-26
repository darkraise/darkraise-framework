using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialPortNamesTests
{
    [Fact]
    public void A_name_has_1_to_64_letters_digits_underscores_hyphens_and_number_signs()
    {
        string[] names = ["COM1", "COM3", "COM256", "com3", "a", "7", "_", "-", "#", "CNCA0", "USB-Serial_1#2", new('Z', 64)];

        Assert.All(names, name => Assert.True(SerialPortNames.IsValid(name), name));
    }

    [Fact]
    public void Any_other_name_is_refused()
    {
        string[] names =
        [
            "",
            " ",
            "COM3 ",
            " COM3",
            "COM3:",
            "COM.3",
            "COM3\0",
            "COM3\n",
            "COM/3",
            @"\\.\COM3",
            @"\\?\COM3",
            @"\\host\pipe\x",
            @"..\COM3",
            "C:",
            "CÖM3",
            "COM\uFF13",
            "COM\u0663",
            new('Z', 65),
        ];

        Assert.All(names, name => Assert.False(SerialPortNames.IsValid(name), name));
        Assert.False(SerialPortNames.IsValid(null));
    }

    [Fact]
    public void The_names_are_ordered_by_their_text_and_then_by_their_number()
    {
        object?[] values = ["COM10", "LPT1", "COM3", "CNCB0", "COM256", "COM4", "CNCA12", "CNCA2", "COM"];

        Assert.Equal(
            new[] { "CNCA2", "CNCA12", "CNCB0", "COM", "COM3", "COM4", "COM10", "COM256", "LPT1" },
            SerialPortNames.Order(values).ToArray()
        );
    }

    // The registry holds what a driver wrote there.
    [Fact]
    public void What_is_no_name_is_left_out_and_a_name_stands_there_once()
    {
        object?[] values = ["COM7", null, 7, new byte[] { 0x43 }, "", @"\\host\pipe\x", "COM7", "com7", new[] { "COM8" }, "COM5"];

        Assert.Equal(new[] { "COM5", "COM7" }, SerialPortNames.Order(values).ToArray());
        Assert.Empty(SerialPortNames.Order([]));
    }

    [Fact]
    public void A_number_may_be_longer_than_any_type_holds()
    {
        string nines = "COM" + new string('9', 60);
        string larger = "COM1" + new string('0', 60);

        Assert.Equal(
            new[] { "COM2", "COM0010", "COM11", nines, larger },
            SerialPortNames.Order([larger, "COM11", nines, "COM0010", "COM2"]).ToArray()
        );
    }

    [Fact]
    public void Names_of_the_same_number_have_one_order()
    {
        string[] ordered = ["COM", "COM0", "COM00", "COM003", "COM03", "COM3"];

        Assert.Equal(ordered, SerialPortNames.Order(Enumerable.Reverse(ordered)).ToArray());
        Assert.Equal(ordered, SerialPortNames.Order(ordered).ToArray());
    }

    // It only reads, and the computer may have any ports or none.
    [Fact]
    public void Every_port_of_this_computer_has_a_name_that_can_be_opened()
    {
        IReadOnlyList<string> names = SerialTerminal.GetPortNames();

        Assert.All(names, name => Assert.True(SerialPortNames.IsValid(name), name));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
