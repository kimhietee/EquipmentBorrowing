using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EquipmentBorrowing.Desktop.Services;
using EquipmentBorrowing.Domain;

namespace EquipmentBorrowing.Desktop.ViewModels;

public partial class MultiCheckoutViewModel : ViewModelBase
{
    private readonly IEquipmentBorrowingApiClient _apiClient;

    public ObservableCollection<Student> Students { get; } = new();
    public ObservableCollection<Equipment> CatalogEquipment { get; } = new();
    public ObservableCollection<Equipment> SelectedItems { get; } = new();

    [ObservableProperty] private Student? selectedStudent;
    [ObservableProperty] private Equipment? equipmentToAdd;
    [ObservableProperty] private Equipment? selectedCheckoutItem;
    [ObservableProperty] private DateTimeOffset? expectedReturnDate = DateTimeOffset.Now.AddDays(7);

    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool hasError;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private string? statusMessage;
    [ObservableProperty] private bool isUnknownOutcome;

    public MultiCheckoutViewModel(IEquipmentBorrowingApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        IsLoading = true;
        HasError = false;
        ErrorMessage = null;

        try
        {
            var studentsResult = await _apiClient.GetStudentsAsync();
            var equipmentResult = await _apiClient.GetEquipmentAsync(availableOnly: false);

            if (!studentsResult.Success || !equipmentResult.Success)
            {
                HasError = true;
                bool isUnreach = studentsResult.IsUnreachable || equipmentResult.IsUnreachable;
                bool isServer = studentsResult.IsServerError || equipmentResult.IsServerError;
                var msg = !studentsResult.Success ? studentsResult.Message : equipmentResult.Message;

                ErrorMessage = isUnreach
                    ? "API is unreachable. Ensure the API is running at the configured address and click Retry."
                    : (isServer ? $"Server/Database error: {msg}" : msg);
                return;
            }

            Students.Clear();
            foreach (var student in studentsResult.Data!)
                Students.Add(student);

            CatalogEquipment.Clear();
            foreach (var item in equipmentResult.Data!)
                CatalogEquipment.Add(item);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void AddItem()
    {
        if (EquipmentToAdd is null)
        {
            StatusMessage = "Please select an equipment item to add.";
            return;
        }

        SelectedItems.Add(EquipmentToAdd);
        StatusMessage = $"Added '{EquipmentToAdd.Identifier} - {EquipmentToAdd.Name}' to checkout list ({SelectedItems.Count} item(s)).";
    }

    [RelayCommand]
    private void RemoveSelectedItem()
    {
        if (SelectedCheckoutItem is null)
            return;

        SelectedItems.Remove(SelectedCheckoutItem);
        SelectedCheckoutItem = null;
    }

    [RelayCommand]
    private void ClearItems()
    {
        SelectedItems.Clear();
        StatusMessage = null;
        IsUnknownOutcome = false;
    }

    [RelayCommand]
    private async Task CheckoutAsync()
    {
        IsUnknownOutcome = false;

        if (SelectedStudent is null)
        {
            StatusMessage = "Please select a student.";
            return;
        }

        var itemIds = SelectedItems.Select(e => e.Id).ToList();
        var result = await _apiClient.CheckoutMultipleAsync(
            SelectedStudent.Id,
            itemIds,
            ExpectedReturnDate?.DateTime ?? DateTime.Today.AddDays(7));

        StatusMessage = result.Message;

        if (result.Success)
        {
            SelectedItems.Clear();
            await LoadAsync();
        }
        else if (result.IsConflict)
        {
            await LoadAsync();
        }
    }
}
