using System.ComponentModel.DataAnnotations;
using Tapori.Domain;

namespace Tapori.Models;

public sealed record ClientList(Client[] Clients, string? Search, bool History, int Page, int Pages);
public sealed record ClientPage(Client Client, Appointment[] Appointments, DirectoryData Directory);
public sealed record EmployeeList(Employee[] Employees, Account[] Accounts, string? Search, bool History);
public sealed record AccountList(Account[] Accounts, Employee[] Employees, bool Inactive);

public sealed class PersonForm
{
    public Guid? Id { get; set; }
    public Guid? Version { get; set; }
    public string? Key { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? Gender { get; set; }
    public Guid? AccountId { get; set; }

    public static PersonForm From(Person person) => new()
    {
        Id = person.Uid, Version = person.Version, Key = (person as Client)?.Key,
        FirstName = person.FirstName, LastName = person.LastName, Email = person.Email, Gender = person.Gender
    };

    public string? Validate(bool client)
    {
        if (string.IsNullOrWhiteSpace(FirstName) || string.IsNullOrWhiteSpace(LastName) ||
            string.IsNullOrWhiteSpace(Gender) || (client && string.IsNullOrWhiteSpace(Key)) ||
            (!client && string.IsNullOrWhiteSpace(Email)))
            return "missing";
        if (!string.IsNullOrWhiteSpace(Email) && !new EmailAddressAttribute().IsValid(Email.Trim()))
            return "invalidEmail";
        return null;
    }

    public void Apply(Person person)
    {
        person.FirstName = FirstName!.Trim();
        person.LastName = LastName!.Trim();
        person.Gender = Gender!.Trim();
        person.Email = Email?.Trim() ?? "";
        person.Touch();
    }
}

public sealed record PersonPage(PersonForm Form, bool IsClient, Account[] Accounts, string? Error = null,
    Client? InactiveMatch = null, bool CanDeactivate = false);

public sealed class UserForm
{
    public Guid? Id { get; set; }
    public Guid? Version { get; set; }
    public string? Email { get; set; }
    public string? ConfirmEmail { get; set; }
    public bool Manager { get; set; }
    public bool MustChange { get; set; } = true;
    public string Language { get; set; } = "en";
}

public sealed record UserPage(UserForm Form, bool Administrator = false, string? Error = null,
    bool Active = true, bool Verified = false, bool CanToggle = false);
