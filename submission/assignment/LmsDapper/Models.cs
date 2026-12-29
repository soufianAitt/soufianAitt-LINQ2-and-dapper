namespace LmsDapper;

// Tables. Dapper fills the properties whose names match the columns of the SELECT.
public sealed class Section
{
    public long Id { get; set; }
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public string SectionCode { get; set; } = "";
    public Course? Course { get; set; }
}

public sealed class Course
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public decimal CreditHours { get; set; }
}

public sealed class Invoice
{
    public long Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal Remaining => TotalAmount - PaidAmount;
    public StudentProfile? Student { get; set; }
}

public sealed class StudentProfile
{
    public string StudentNumber { get; set; } = "";
    public User? User { get; set; }
}

public sealed class User
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
}

// Query results. Dapper calls the constructor, so names and types must match the columns.
public sealed record CourseRow(string Code, string Title, decimal CreditHours, string DepartmentName);
public sealed record LoginUser(long Id, string FirstName, byte Status);
public sealed record Dashboard(int ActiveStudents, int OpenSections, int UnpaidInvoices);
public sealed record SectionRow(string SectionCode, string CourseCode, string CourseTitle, int Students);
public sealed record TermStats(string TermCode, int Enrolled, int Completed, int Failed, decimal? AverageScore);
