using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Win32UI.Automation.Capture;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class CaptureAotSafetyTests
{
    const string Namespace = "Darkraise.Win32UI.Automation.Capture";

    [Fact]
    public void TheCapturePublicApi_CarriesNoRequiresAttribute()
    {
        var offenders = typeof(WindowPicker)
            .Assembly.GetExportedTypes()
            .Where(type => type.Namespace == Namespace)
            .SelectMany(type =>
                type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Prepend(type)
            )
            .SelectMany(WithAccessors)
            .Where(member =>
                member.IsDefined(typeof(RequiresDynamicCodeAttribute), false)
                || member.IsDefined(typeof(RequiresUnreferencedCodeAttribute), false)
            )
            .Select(member => $"{member.DeclaringType?.Name}.{member.Name}")
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void TheCaptureNamespace_ExportsThePickersAndTheirResultsOnly()
    {
        var exported = typeof(WindowPicker)
            .Assembly.GetExportedTypes()
            .Where(type => type.Namespace == Namespace)
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "ElementPicker",
                "PickedElement",
                "PickedPoint",
                "PickedRegion",
                "PickedWindow",
                "PointPicker",
                "RegionPicker",
                "RegionPickerOptions",
                "WindowPicker",
            ],
            exported
        );
    }

    [Fact]
    public async Task ACancelledToken_CompletesEveryPickerWithNull_WithoutAnOverlay()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var window = WindowPicker.PickAsync(cancelled.Token);
        var element = ElementPicker.PickAsync(cancelled.Token);
        var region = RegionPicker.PickAsync(null, cancelled.Token);
        var point = PointPicker.PickAsync(cancelled.Token);
        Assert.True(window.IsCompletedSuccessfully);
        Assert.True(element.IsCompletedSuccessfully);
        Assert.True(region.IsCompletedSuccessfully);
        Assert.True(point.IsCompletedSuccessfully);
        Assert.Null(await window);
        Assert.Null(await element);
        Assert.Null(await region);
        Assert.Null(await point);
    }

    // A property's attributes sit on its accessors.
    static IEnumerable<MemberInfo> WithAccessors(MemberInfo member) =>
        member is PropertyInfo property ? property.GetAccessors().Prepend<MemberInfo>(property) : [member];
}
