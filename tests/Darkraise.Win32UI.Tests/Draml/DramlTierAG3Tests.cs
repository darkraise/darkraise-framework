namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierAG3Tests
{
    public DramlTierAG3Tests() => ThemeManager.Initialize();

    [Fact]
    public void InputOTP_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse("""<View><InputOTP Length="4" Value="12" NumericOnly="true" BusyText="Checking" /></View>""");

        var otp = Assert.IsType<InputOTP>(view.Root);
        Assert.Equal(4, otp.Length);
        Assert.Equal("12", otp.Value);
        Assert.True(otp.NumericOnly);
        Assert.Equal("Checking", otp.BusyText);
    }

    [Fact]
    public void InputOTP_HasErrorAndBusy_Apply()
    {
        var view = DramlView.Parse("""<View><InputOTP HasError="true" IsBusy="true" /></View>""");

        var otp = Assert.IsType<InputOTP>(view.Root);
        Assert.True(otp.HasError);
        Assert.True(otp.IsBusy);
    }

    [Fact]
    public void InputOTP_Value_BindsTwoWay()
    {
        var vm = new OtpViewModel { Code = "12" };
        var view = DramlView.Parse("""<View><InputOTP Name="otp" Value="{Bind Code}" /></View>""", vm);
        var otp = view.Find<InputOTP>("otp");

        Assert.Equal("12", otp.Value); // initial push in

        vm.Code = "345";
        Assert.Equal("345", otp.Value); // source update flows to control

        otp.Value = "6789";
        Assert.Equal("6789", vm.Code); // ValueChanged writes back to the source
    }

    [Fact]
    public void SignaturePad_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse(
            """<View><SignaturePad StrokeColor="#112233" PadColor="#FAFAFA" StrokeWidth="4.5" HasError="true" /></View>"""
        );

        var pad = Assert.IsType<SignaturePad>(view.Root);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(0x11, 0x22, 0x33), pad.StrokeColor);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(0xFA, 0xFA, 0xFA), pad.PadColor);
        Assert.Equal(4.5f, pad.StrokeWidth);
        Assert.True(pad.HasError);
    }

    [Fact]
    public void Kbd_TextAndSize_Apply()
    {
        var view = DramlView.Parse("""<View><Kbd Text="Ctrl" Size="Lg" /></View>""");

        var kbd = Assert.IsType<Kbd>(view.Root);
        Assert.Equal("Ctrl", kbd.Text);
        Assert.Equal(Kbd.KbdSize.Lg, kbd.Size);
    }

    [Fact]
    public void Highlight_TextAndQuery_Apply()
    {
        var view = DramlView.Parse("""<View><Highlight Text="readme.md" Query="me" /></View>""");

        var highlight = Assert.IsType<Highlight>(view.Root);
        Assert.Equal("readme.md", highlight.Text);
        Assert.Equal("me", highlight.Query);
    }

    [Fact]
    public void Marquee_ScalarAttributes_Apply()
    {
        var view = DramlView.Parse("""<View><Marquee Text="Breaking news" PixelsPerSecond="80" IsScrolling="false" /></View>""");

        var marquee = Assert.IsType<Marquee>(view.Root);
        Assert.Equal("Breaking news", marquee.Text);
        Assert.Equal(80f, marquee.PixelsPerSecond);
        Assert.False(marquee.IsScrolling);
    }

    [Fact]
    public void NotificationBell_UnreadCount_Applies()
    {
        var view = DramlView.Parse("""<View><NotificationBell UnreadCount="7" /></View>""");

        Assert.Equal(7, Assert.IsType<NotificationBell>(view.Root).UnreadCount);
    }

    private sealed class OtpViewModel : DarkraisePropertyChangedBase
    {
        private string _code = "";

        public string Code
        {
            get => _code;
            set => Set(ref _code, value);
        }
    }
}
