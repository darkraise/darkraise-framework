using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Darkraise.Extensions;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx;

/// <summary>
/// Base ViewModel for entity editors with validation support.
/// </summary>
/// <typeparam name="TModel">The type of model being edited.</typeparam>
public abstract class EditorViewModelBase<TModel> : DarkraiseScreen, INotifyDataErrorInfo
    where TModel : class, new()
{
    /// <summary>
    /// Raised when validation errors change for a property.
    /// </summary>
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    /// <summary>
    /// Raised when edit mode changes.
    /// </summary>
    public event EventHandler<bool>? EditModeChanged;

    /// <summary>
    /// Raised when saving succeeds.
    /// </summary>
    public event EventHandler<TModel>? SaveSuccess;

    /// <summary>
    /// Raised when saving fails.
    /// </summary>
    public event EventHandler<string>? SaveFailed;

    private static readonly ConcurrentDictionary<string, Delegate> _compiledExpressions = new();

    private readonly Dictionary<string, PropertyInfo> _properties;
    private readonly Dictionary<string, List<object>> _validationErrorsByProperty = [];

    /// <summary>
    /// The item being edited.
    /// </summary>
    protected TModel _item = new();

    /// <summary>
    /// Gets or sets the entity display name.
    /// </summary>
    protected string EntityName { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the save button text.
    /// </summary>
    public virtual string SaveButtonContent => "Save";

    /// <summary>
    /// Gets the cancel button text.
    /// </summary>
    public virtual string CancelButtonContent => IsReadOnly ? "OK" : "Cancel";

    private ICommand? _saveCommand;
    private ICommand? _cancelCommand;
    private bool _editMode;

    /// <summary>
    /// Gets or sets whether the editor is in edit mode (vs create mode).
    /// </summary>
    public bool IsInEditMode
    {
        get => _editMode;
        set
        {
            if (Set(ref _editMode, value, nameof(IsInEditMode)))
            {
                EditModeChanged?.Invoke(this, _editMode);
            }
        }
    }

    /// <inheritdoc />
    public bool HasErrors => _validationErrorsByProperty.Count != 0;

    /// <summary>
    /// Gets whether the model is valid and can be saved.
    /// </summary>
    public bool CanSave => !HasErrors;

    /// <summary>
    /// Gets or sets whether the editor is read-only.
    /// </summary>
    public bool IsReadOnly { get; set; }

    /// <summary>
    /// Creates a new EditorViewModelBase.
    /// </summary>
    protected EditorViewModelBase()
    {
        _properties = GetType()
            .GetProperties()
            .Where(p => p.GetCustomAttributes<ValidationAttribute>().Any())
            .ToDictionary(p => p.Name);
    }

    /// <summary>
    /// Notifies that a field changed and validates it.
    /// </summary>
    protected virtual void NotifyOfFieldChange([CallerMemberName] string? propertyName = null)
    {
        if (propertyName is not null)
        {
            NotifyOfPropertyChange(propertyName);
            ValidateProperty(propertyName);
            NotifyOfPropertyChange(nameof(CanSave));
        }
    }

    /// <summary>
    /// Command to save the current item.
    /// </summary>
    public ICommand SaveCommand => _saveCommand ??= new RelayCommand(() => _ = Save());

    /// <summary>
    /// Command to cancel editing.
    /// </summary>
    public ICommand CancelCommand => _cancelCommand ??= new RelayCommand(() => _ = Cancel());

    /// <summary>
    /// Saves the editing item. Override to provide save logic.
    /// </summary>
    protected abstract Task<ActionResult> SaveEditingItem();

    /// <summary>
    /// Called when saving succeeds. Default closes the dialog with a positive result.
    /// </summary>
    protected virtual void OnSavingSuccess() => _ = TryCloseAsync(true);

    /// <summary>
    /// Called when saving fails.
    /// </summary>
    protected virtual void OnSavingFailed(string reason) { }

    /// <summary>
    /// Saves the current item.
    /// </summary>
    public async Task Save()
    {
        await RunBlockUITask(async () =>
        {
            var result = await SaveEditingItem();
            if (result.IsSuccess)
            {
                OnSavingSuccess();
                SaveSuccess?.Invoke(this, _item);
            }
            else
            {
                OnSavingFailed(result.Reason);
                SaveFailed?.Invoke(this, result.Reason);
            }
        });
    }

    /// <summary>
    /// Cancels editing. Default closes the dialog with a negative result.
    /// </summary>
    public virtual Task Cancel() => TryCloseAsync(false);

    /// <summary>
    /// Initializes the editing item.
    /// </summary>
    /// <param name="entityName">The entity display name.</param>
    /// <param name="item">Optional existing item to edit.</param>
    public void InitializeEditingItem(string entityName, TModel? item = null)
    {
        EntityName = entityName;
        IsInEditMode = item != null;
        if (item is not null)
        {
            _item = item;
        }
        ValidateModel();
        DisplayName = PopulateDisplayName();
        OnAfterEditingItemInitialized();
    }

    /// <summary>
    /// Called after editing item is initialized.
    /// </summary>
    protected virtual void OnAfterEditingItemInitialized() { }

    /// <summary>
    /// Creates the display name for the editor.
    /// </summary>
    protected virtual string PopulateDisplayName()
    {
        return IsInEditMode ? $"Edit {EntityName}" : $"Create {EntityName}";
    }

    /// <inheritdoc />
    public IEnumerable GetErrors(string? propertyName)
    {
        return propertyName is not null && _validationErrorsByProperty.TryGetValue(propertyName, out var errors)
            ? errors
            : Array.Empty<object>();
    }

    /// <summary>
    /// Validates a single property.
    /// </summary>
    public bool ValidateProperty(string propertyName)
    {
        if (_properties.TryGetValue(propertyName, out var propInfo))
        {
            var errors = new List<object>();
            foreach (var attribute in propInfo.GetCustomAttributes<ValidationAttribute>())
            {
                if (!attribute.IsValid(propInfo.GetValue(this)))
                {
                    errors.Add(attribute.FormatErrorMessage(propertyName));
                }
            }

            if (errors.Count != 0)
            {
                _validationErrorsByProperty[propertyName] = errors;
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
                return false;
            }
            if (_validationErrorsByProperty.Remove(propertyName))
            {
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            }
        }

        return true;
    }

    /// <summary>
    /// Validates the entire model.
    /// </summary>
    public bool ValidateModel()
    {
        bool isValid = true;
        foreach (string propertyName in _properties.Keys)
        {
            isValid &= ValidateProperty(propertyName);
        }
        return isValid;
    }

    /// <summary>
    /// Sets a property on the model using an expression.
    /// </summary>
    protected bool Set<TProperty>(
        Expression<Func<TModel, TProperty>> propertySelector,
        TProperty newValue,
        Action? successCallback = null,
        [CallerMemberName] string? propertyName = null
    )
    {
        var memberName = propertySelector.GetMemberInfo().Name;
        var compiled = (Func<TModel, TProperty>)_compiledExpressions.GetOrAdd(
            $"{typeof(TModel).FullName}.{memberName}",
            _ => propertySelector.Compile()
        );
        var propertyValue = compiled(_item);
        if (!Equals(propertyValue, newValue))
        {
            _item.GetType().GetProperty(memberName)?.SetValue(_item, newValue);
            NotifyOfFieldChange(propertyName);
            successCallback?.Invoke();
            return true;
        }
        return false;
    }
}
