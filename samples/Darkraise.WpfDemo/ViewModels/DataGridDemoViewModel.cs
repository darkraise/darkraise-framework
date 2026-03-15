using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class DataGridDemoViewModel : DarkraiseScreen
{
    private PersonModel? _selectedPerson;
    private string _searchText = string.Empty;

    public DataGridDemoViewModel()
    {
        DisplayName = "DataGrid";
        People = new ObservableCollection<PersonModel>(GenerateSampleData());
        FilteredPeople = new ObservableCollection<PersonModel>(People);
    }

    public ObservableCollection<PersonModel> People { get; }
    public ObservableCollection<PersonModel> FilteredPeople { get; }

    public PersonModel? SelectedPerson
    {
        get => _selectedPerson;
        set => Set(ref _selectedPerson, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
                ApplyFilter();
        }
    }

    public ICommand AddPersonCommand => new RelayCommand(AddPerson);
    public ICommand DeletePersonCommand => new RelayCommand(() => SelectedPerson is not null, DeletePerson);
    public ICommand RefreshCommand => new RelayCommand(RefreshData);

    private void AddPerson()
    {
        var newPerson = new PersonModel
        {
            Id = People.Count > 0 ? People.Max(p => p.Id) + 1 : 1,
            FirstName = "New",
            LastName = "Person",
            Email = "new.person@example.com",
            Department = "Unassigned",
            JoinDate = DateTime.Today,
            IsActive = true
        };

        People.Add(newPerson);
        ApplyFilter();
        SelectedPerson = newPerson;
    }

    private void DeletePerson()
    {
        if (SelectedPerson is null)
            return;

        People.Remove(SelectedPerson);
        ApplyFilter();
        SelectedPerson = null;
    }

    private async void RefreshData()
    {
        await RunBlockUITask(async () =>
        {
            await Task.Delay(1000); // Simulate loading
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                People.Clear();
                foreach (var person in GenerateSampleData())
                    People.Add(person);
                ApplyFilter();
            });
        });
    }

    private void ApplyFilter()
    {
        FilteredPeople.Clear();

        var filtered = string.IsNullOrWhiteSpace(SearchText)
            ? People
            : People.Where(p =>
                p.FirstName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                p.LastName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                p.Email.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                p.Department.Contains(SearchText, StringComparison.OrdinalIgnoreCase));

        foreach (var person in filtered)
            FilteredPeople.Add(person);
    }

    private static List<PersonModel> GenerateSampleData() =>
    [
        new() { Id = 1, FirstName = "John", LastName = "Doe", Email = "john.doe@example.com", Department = "Engineering", JoinDate = new DateTime(2020, 3, 15), IsActive = true },
        new() { Id = 2, FirstName = "Jane", LastName = "Smith", Email = "jane.smith@example.com", Department = "Marketing", JoinDate = new DateTime(2019, 7, 22), IsActive = true },
        new() { Id = 3, FirstName = "Bob", LastName = "Johnson", Email = "bob.johnson@example.com", Department = "Sales", JoinDate = new DateTime(2021, 1, 10), IsActive = false },
        new() { Id = 4, FirstName = "Alice", LastName = "Williams", Email = "alice.williams@example.com", Department = "Engineering", JoinDate = new DateTime(2018, 11, 5), IsActive = true },
        new() { Id = 5, FirstName = "Charlie", LastName = "Brown", Email = "charlie.brown@example.com", Department = "HR", JoinDate = new DateTime(2022, 4, 18), IsActive = true },
        new() { Id = 6, FirstName = "Diana", LastName = "Miller", Email = "diana.miller@example.com", Department = "Finance", JoinDate = new DateTime(2020, 8, 30), IsActive = true },
        new() { Id = 7, FirstName = "Edward", LastName = "Davis", Email = "edward.davis@example.com", Department = "Engineering", JoinDate = new DateTime(2021, 6, 12), IsActive = false },
        new() { Id = 8, FirstName = "Fiona", LastName = "Garcia", Email = "fiona.garcia@example.com", Department = "Marketing", JoinDate = new DateTime(2019, 2, 28), IsActive = true }
    ];
}

public class PersonModel
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public DateTime JoinDate { get; set; }
    public bool IsActive { get; set; }

    public string FullName => $"{FirstName} {LastName}";
}
