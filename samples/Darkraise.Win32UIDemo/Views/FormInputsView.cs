using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class FormInputsView : ViewBase<FormInputsViewModel>
{
    protected override Control BuildView(FormInputsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Form Inputs").FontSize(FontSize.Xl).Bold(),
                View.Label("Form-binding scaffolds, typed input variants, and file-handling controls.").Muted(),
                View.Divider(),

                View.Label("Field").FontSize(FontSize.Lg).Bold(),
                View.Label("Wraps label + input + hint/error footer.").Muted(),
                new Field { Label = "Email", Hint = "We'll never share your email.", Required = true, Input = new TextBox { Placeholder = "you@example.com", Width = 320 } },
                new Field { Label = "Password", Error = "Must be at least 8 characters.", Input = new PasswordInput { Width = 320 } },

                View.Divider(),
                View.Label("Fieldset").FontSize(FontSize.Lg).Bold(),
                View.Label("Grouped border with a legend caption.").Muted(),
                BuildFieldset(),

                View.Divider(),
                View.Label("Textarea").FontSize(FontSize.Lg).Bold(),
                new Textarea { Width = 480, Height = 96, Placeholder = "Multi-line text…" },

                View.Divider(),
                View.Label("NumberInput").FontSize(FontSize.Lg).Bold(),
                View.Label("Spin buttons on the right edge. Step / Min / Max gate the value.").Muted(),
                new NumberInput { Width = 140, Value = 5, Step1 = 1, Min = 0, Max = 100 },

                View.Divider(),
                View.Label("PasswordInput").FontSize(FontSize.Lg).Bold(),
                new PasswordInput { Width = 280, Placeholder = "••••••••" },

                View.Divider(),
                View.Label("DateInput").FontSize(FontSize.Lg).Bold(),
                View.Label("Plain text input with yyyy-MM-dd placeholder + DateOnly parsing.").Muted(),
                new DateInput { Width = 160 },

                View.Divider(),
                View.Label("TimePicker").FontSize(FontSize.Lg).Bold(),
                View.Label("Plain text input with HH:mm placeholder + TimeOnly parsing.").Muted(),
                new TimePicker { Width = 100 },

                View.Divider(),
                View.Label("TagsInput").FontSize(FontSize.Lg).Bold(),
                View.Label("Type and press comma to add a tag.").Muted(),
                new TagsInput { Width = 480 },

                View.Divider(),
                View.Label("Editable").FontSize(FontSize.Lg).Bold(),
                View.Label("Click the value to switch into edit mode.").Muted(),
                new Editable { Value = "Click to edit me" },

                View.Divider(),
                View.Label("InputOTP").FontSize(FontSize.Lg).Bold(),
                View.Label("Six separated character boxes for verification codes.").Muted(),
                new InputOTP { Length = 6 },

                View.Divider(),
                View.Label("FileUpload").FontSize(FontSize.Lg).Bold(),
                View.Label("Dashed drop zone. Click handler should integrate a real file dialog.").Muted(),
                new FileUpload { Width = 480, Height = 96 },

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildFieldset()
    {
        var fs = new Fieldset { Legend = "Notification preferences", Width = 480 };
        fs.Add(new CheckBox { Text = "Product updates" });
        fs.Add(new CheckBox { Text = "Security alerts" });
        fs.Add(new CheckBox { Text = "Marketing email" });
        return fs;
    }
}
