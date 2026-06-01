using System.Collections.ObjectModel;
using Darkraise.Mvvm;
using Darkraise.ThemeDemo.Models;

namespace Darkraise.ThemeDemo.ViewModels;

public class ListsDemoViewModel : DarkraiseScreen
{
    public ListsDemoViewModel()
    {
        DisplayName = "Lists";

        SampleUsers =
        [
            new()
            {
                Id = 1,
                Name = "Alice Johnson",
                Email = "alice@example.com",
                Active = true,
                Role = "Lead",
                Department = "Engineering",
                JoinDate = new(2022, 3, 15),
                Progress = 85,
            },
            new()
            {
                Id = 2,
                Name = "Bob Smith",
                Email = "bob@example.com",
                Active = true,
                Role = "Designer",
                Department = "Design",
                JoinDate = new(2021, 7, 1),
                Progress = 62,
            },
            new()
            {
                Id = 3,
                Name = "Carol White",
                Email = "carol@example.com",
                Active = false,
                Role = "Analyst",
                Department = "Marketing",
                JoinDate = new(2023, 1, 10),
                Progress = 45,
            },
            new()
            {
                Id = 4,
                Name = "David Brown",
                Email = "david@example.com",
                Active = true,
                Role = "Developer",
                Department = "Engineering",
                JoinDate = new(2020, 11, 20),
                Progress = 93,
            },
            new()
            {
                Id = 5,
                Name = "Eve Davis",
                Email = "eve@example.com",
                Active = true,
                Role = "Manager",
                Department = "Sales",
                JoinDate = new(2023, 6, 5),
                Progress = 71,
            },
            new()
            {
                Id = 6,
                Name = "Frank Miller",
                Email = "frank@example.com",
                Active = false,
                Role = "Developer",
                Department = "Support",
                JoinDate = new(2022, 9, 12),
                Progress = 30,
            },
            new()
            {
                Id = 7,
                Name = "Grace Lee",
                Email = "grace@example.com",
                Active = true,
                Role = "Lead",
                Department = "Engineering",
                JoinDate = new(2021, 4, 18),
                Progress = 88,
            },
            new()
            {
                Id = 8,
                Name = "Henry Wilson",
                Email = "henry@example.com",
                Active = true,
                Role = "Designer",
                Department = "Design",
                JoinDate = new(2024, 2, 1),
                Progress = 55,
            },
        ];
    }

    public string[] Departments { get; } = ["Engineering", "Design", "Marketing", "Sales", "Support", "HR", "Finance"];

    public ObservableCollection<SampleUser> SampleUsers { get; }
}
