using Darkraise.WpfEx;
using System.Windows;

namespace Darkraise.WpfDemo.Views;

public partial class ShellView : Window
{
    public ShellView()
    {
        MaterialDesignWindowHelper.RegisterCommands(this);
        InitializeComponent();
    }
}
