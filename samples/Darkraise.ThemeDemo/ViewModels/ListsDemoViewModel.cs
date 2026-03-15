using System.Collections.ObjectModel;
using Darkraise.ThemeDemo.Models;
using Darkraise.WpfEx;

namespace Darkraise.ThemeDemo.ViewModels;

public class ListsDemoViewModel : DarkraiseScreen
{
    public ListsDemoViewModel()
    {
        DisplayName = "Lists";

        SampleUsers =
        [
            new() { Id = 1, Name = "Alice Johnson", Email = "alice@example.com", Active = true, Department = "Engineering" },
            new() { Id = 2, Name = "Bob Smith", Email = "bob@example.com", Active = true, Department = "Design" },
            new() { Id = 3, Name = "Carol White", Email = "carol@example.com", Active = false, Department = "Marketing" },
            new() { Id = 4, Name = "David Brown", Email = "david@example.com", Active = true, Department = "Engineering" },
            new() { Id = 5, Name = "Eve Davis", Email = "eve@example.com", Active = true, Department = "Sales" },
            new() { Id = 6, Name = "Frank Miller", Email = "frank@example.com", Active = false, Department = "Support" },
            new() { Id = 7, Name = "Grace Lee", Email = "grace@example.com", Active = true, Department = "Engineering" },
            new() { Id = 8, Name = "Henry Wilson", Email = "henry@example.com", Active = true, Department = "Design" },
        ];
    }

    public ObservableCollection<SampleUser> SampleUsers { get; }
}
