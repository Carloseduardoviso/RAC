namespace RAC.Application;

// Pure planning policy. Persistence and authorization belong to the caller.
public static class RacDepartmentPolicy
{
    public sealed record Department(string Id, string Name, bool Active, bool Essential, IReadOnlyList<string> Roles);
    public static Department Create(string id, string name, IEnumerable<string> roles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(roles);
        if (id.Trim().Length > 80 || name.Trim().Length > 100 || id.Any(char.IsControl) || name.Any(char.IsControl))
            throw new ArgumentException("Invalid department identity.");
        var normalized = roles.Select(x => x?.Trim() ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length == 0 || normalized.Any(x => x.Length == 0 || x.Length > 100 || x.Any(char.IsControl)))
            throw new ArgumentException("Invalid roles.", nameof(roles));
        return new(id.Trim(), name.Trim(), true, false, Array.AsReadOnly(normalized));
    }

    public static Department Deactivate(Department department, int assignedMembers)
    {
        ArgumentNullException.ThrowIfNull(department);
        if (department.Essential || assignedMembers != 0)
            throw new InvalidOperationException("Department cannot be deactivated.");
        return department with { Active = false };
    }

    public static (Department Target, Department Source) Merge(Department target, Department source, int sourceMembers)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        if (!target.Active || !source.Active || string.Equals(target.Id.Trim(), source.Id.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid merge.");
        var retired = Deactivate(source, sourceMembers);
        var roles = Array.AsReadOnly(target.Roles.Concat(source.Roles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        return (target with { Roles = roles }, retired);
    }
}
