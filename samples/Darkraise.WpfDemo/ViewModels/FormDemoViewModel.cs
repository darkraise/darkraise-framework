using System.ComponentModel.DataAnnotations;
using System.Windows.Input;
using Caliburn.Micro;
using Darkraise.Logging;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class FormDemoViewModel : DarkraiseScreen
{
    private string _firstName = string.Empty;
    private string _lastName = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private string _address = string.Empty;
    private string _city = string.Empty;
    private string _country = "United States";
    private bool _subscribeToNewsletter;
    private string _notes = string.Empty;
    private string _formResult = string.Empty;

    public FormDemoViewModel()
    {
        DisplayName = "Form";
    }

    [Required(ErrorMessage = "First name is required")]
    public string FirstName
    {
        get => _firstName;
        set => Set(ref _firstName, value);
    }

    [Required(ErrorMessage = "Last name is required")]
    public string LastName
    {
        get => _lastName;
        set => Set(ref _lastName, value);
    }

    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email format")]
    public string Email
    {
        get => _email;
        set => Set(ref _email, value);
    }

    public string Phone
    {
        get => _phone;
        set => Set(ref _phone, value);
    }

    public string Address
    {
        get => _address;
        set => Set(ref _address, value);
    }

    public string City
    {
        get => _city;
        set => Set(ref _city, value);
    }

    public string Country
    {
        get => _country;
        set => Set(ref _country, value);
    }

    public bool SubscribeToNewsletter
    {
        get => _subscribeToNewsletter;
        set => Set(ref _subscribeToNewsletter, value);
    }

    public string Notes
    {
        get => _notes;
        set => Set(ref _notes, value);
    }

    public string FormResult
    {
        get => _formResult;
        set => Set(ref _formResult, value);
    }

    public List<string> Countries { get; } =
    [
        "United States",
        "Canada",
        "United Kingdom",
        "Germany",
        "France",
        "Japan",
        "Australia"
    ];

    public ICommand SubmitCommand => new RelayCommand(Submit);
    public ICommand ClearCommand => new RelayCommand(Clear);

    private void Submit()
    {
        FormResult = $"""
            Form Submitted!

            Name: {FirstName} {LastName}
            Email: {Email}
            Phone: {Phone}
            Address: {Address}, {City}, {Country}
            Newsletter: {(SubscribeToNewsletter ? "Yes" : "No")}
            Notes: {Notes}
            """;

        Logger.Information($"Form submitted for {FirstName} {LastName}");
    }

    private void Clear()
    {
        FirstName = string.Empty;
        LastName = string.Empty;
        Email = string.Empty;
        Phone = string.Empty;
        Address = string.Empty;
        City = string.Empty;
        Country = "United States";
        SubscribeToNewsletter = false;
        Notes = string.Empty;
        FormResult = string.Empty;
    }
}
