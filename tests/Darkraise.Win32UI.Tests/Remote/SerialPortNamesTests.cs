using Darkraise.Win32UI.Remote;
using Microsoft.Win32;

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

    // Drivers of Bluetooth ports are reported to leave characters behind the end of the name.
    [Fact]
    public void A_name_ends_at_its_first_NUL()
    {
        object?[] values = ["COM5\0junk", "COM4\0\0", "\0COM6", "COM4", "\0"];

        Assert.Equal(new[] { "COM4", "COM5" }, SerialPortNames.Order(values).ToArray());
    }

    // Windows keeps the device as the name of a value and the port as its data.
    [Fact]
    public void The_ports_are_the_data_of_the_values_of_a_key()
    {
        string path = $@"Software\Darkraise.Tests.{Guid.NewGuid():N}";
        Assert.Empty(SerialTerminal.GetPortNames(Registry.CurrentUser, path));
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
            {
                Assert.Empty(SerialTerminal.GetPortNames(Registry.CurrentUser, path));
                key.SetValue(@"\Device\Serial0", "COM12");
                key.SetValue(@"\Device\BthModem0", "COM3\0x");
                key.SetValue("COM99", "COM7");
                key.SetValue("COM98", 7);
                key.SetValue("COM97", new byte[] { 0x43 });
                key.SetValue("COM96", new[] { "COM8" });
                key.SetValue("COM95", "");
            }

            Assert.Equal(new[] { "COM3", "COM7", "COM12" }, SerialTerminal.GetPortNames(Registry.CurrentUser, path).ToArray());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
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
