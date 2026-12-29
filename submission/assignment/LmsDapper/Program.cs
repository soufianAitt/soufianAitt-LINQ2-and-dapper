using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Dapper;
using LmsDapper;
using Microsoft.Data.SqlClient;

// Same number format on every machine, and the → character in the console.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

// Status numbers in LmsTrainingLab. No table names them, so they are read from the data itself:
// for example, every invoice with status 4 is fully paid and every invoice with status 3 is partly paid.
const int CurrentTermStatus = 1;
const int ActiveUserStatus = 1;
const int OpenSectionStatus = 2;
const int PaidInvoiceStatus = 4;
int[] unpaidInvoiceStatuses = [2, 3, 5]; // issued, partly paid, overdue; 1 (draft) and 6 (cancelled) are not owed.
                                         // The names of 5 and 6 are assumed: the data only shows nothing was paid.
const int PaymentKind = 1;               // 2 = refund
const int CompletedPaymentStatus = 2;

// The connection string comes from appsettings.json. The password is never in the project:
// it is read from the LMS_DB_PASSWORD environment variable (not needed with Windows login).
var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")))!;
var connectionSettings = new SqlConnectionStringBuilder(settings["ConnectionStrings"]!["LmsTrainingLab"]!.GetValue<string>());
if (!connectionSettings.IntegratedSecurity)
{
    var password = Environment.GetEnvironmentVariable("LMS_DB_PASSWORD");
    if (string.IsNullOrEmpty(password))
    {
        Console.WriteLine("Set the LMS_DB_PASSWORD environment variable to your SQL Server password, then run again.");
        return;
    }

    connectionSettings.Password = password;
}

var connectionString = connectionSettings.ConnectionString;

// D01
Title("D01", "Course search page");
PrintCoursePage(1, await SearchCoursesAsync("CS", "data", 3, page: 1));
PrintCoursePage(2, await SearchCoursesAsync(null, null, null, page: 2));

async Task<List<CourseRow>> SearchCoursesAsync(string? departmentCode, string? titleText, decimal? minimumHours, int page)
{
    var filters = new List<string>();
    var parameters = new DynamicParameters();

    if (!string.IsNullOrWhiteSpace(departmentCode))
    {
        filters.Add("d.Code = @DepartmentCode");
        parameters.Add("DepartmentCode", departmentCode);
    }

    if (!string.IsNullOrWhiteSpace(titleText))
    {
        filters.Add("c.Title LIKE '%' + @TitleText + '%'");
        parameters.Add("TitleText", titleText);
    }

    if (minimumHours.HasValue)
    {
        filters.Add("c.CreditHours >= @MinimumHours");
        parameters.Add("MinimumHours", minimumHours);
    }

    parameters.Add("Page", page);
    parameters.Add("PageSize", 10);

    // Only the fixed filter texts above are joined into the SQL. Every value stays a parameter.
    var where = filters.Count == 0 ? "" : "WHERE " + string.Join(" AND ", filters);

    using var connection = new SqlConnection(connectionString);
    var courses = await connection.QueryAsync<CourseRow>(
        $"""
        SELECT c.Code, c.Title, c.CreditHours, d.Name AS DepartmentName
        FROM academic.Courses AS c
        JOIN academic.Departments AS d ON d.Id = c.DepartmentId
        {where}
        ORDER BY c.Title, c.Id
        OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY
        """,
        parameters);
    return courses.AsList();
}

void PrintCoursePage(int page, List<CourseRow> courses)
{
    if (courses.Count == 0)
        Console.WriteLine($"{page} | no courses found");

    foreach (var course in courses)
        Console.WriteLine($"{page} | {course.Code} | {course.Title} | {course.CreditHours:0.##} | {course.DepartmentName}");
}

// D02
// Why SingleOrDefault and not FirstOrDefault?
// the email musst belong to one person only and the singleordefault returns
// null 0 rows and throws exception for two rows, so a duplicated email is
// noticed and firstOrDefault would hide the problem and log the person 
Title("D02", "Login screen");
await LoginAsync(await FindExistingEmailAsync());
await LoginAsync("ghost@simulation.academy");

async Task<string> FindExistingEmailAsync()
{
    using var connection = new SqlConnection(connectionString);
    return await connection.QueryFirstAsync<string>(
        "SELECT TOP (1) Email FROM [identity].Users WHERE IsDeleted = @IsDeleted ORDER BY Id",
        new { IsDeleted = false });
}

async Task LoginAsync(string email)
{
    using var connection = new SqlConnection(connectionString);
    var user = await connection.QuerySingleOrDefaultAsync<LoginUser>(
        "SELECT Id, FirstName, Status FROM [identity].Users WHERE Email = @Email AND IsDeleted = @IsDeleted",
        new { Email = email, IsDeleted = false });

    Console.WriteLine(user is null ? "wrong e-mail or password" : $"welcome {user.FirstName}");
}

// D03
// Run the program twice: the second run finds CS999 and changes nothing.
Title("D03", "Add CS999, then rename it");
await SaveCloudSecurityCourseAsync();

async Task SaveCloudSecurityCourseAsync()
{
    const string code = "CS999";
    using var connection = new SqlConnection(connectionString);

    var existingId = await connection.QueryFirstOrDefaultAsync<int?>(
        "SELECT Id FROM academic.Courses WHERE Code = @Code",
        new { Code = code });

    if (existingId.HasValue)
    {
        Console.WriteLine($"create | {code} already exists (Id {existingId})");
    }
    else
    {
        var newId = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO academic.Courses (DepartmentId, Code, Title, CreditHours)
            OUTPUT INSERTED.Id
            SELECT d.Id, @Code, @Title, @CreditHours
            FROM academic.Departments AS d
            WHERE d.Code = @DepartmentCode
            """,
            new { Code = code, Title = "Cloud Security", CreditHours = 3m, DepartmentCode = "CS" });
        Console.WriteLine($"create | created {code}, Id {newId}");
    }

    var updatedRows = await connection.ExecuteAsync(
        """
        UPDATE academic.Courses
        SET Title = @Title, CreditHours = @CreditHours
        WHERE Code = @Code AND (Title <> @Title OR CreditHours <> @CreditHours)
        """,
        new { Code = code, Title = "Cloud Security Engineering", CreditHours = 4m });
    Console.WriteLine(updatedRows == 0
        ? "update | 0 rows updated: already up to date"
        : $"update | {updatedRows} row updated");

    var course = await connection.QuerySingleAsync<Course>(
        "SELECT Id, Code, Title, CreditHours FROM academic.Courses WHERE Code = @Code",
        new { Code = code });
    Console.WriteLine($"verify | {course.Code} | {course.Title} | {course.CreditHours:0.##} h");
}

// D04
Title("D04", "Dean dashboard: active students, open sections, unpaid invoices");
await ShowDashboardAsync();

async Task ShowDashboardAsync()
{
    using var connection = new SqlConnection(connectionString);
    var dashboard = await connection.QuerySingleAsync<Dashboard>(
        """
        SELECT
            (SELECT COUNT(*)
             FROM [identity].StudentProfiles AS sp
             JOIN [identity].Users AS u ON u.Id = sp.UserId
             WHERE u.Status = @ActiveUser AND u.IsDeleted = 0) AS ActiveStudents,
            (SELECT COUNT(*)
             FROM delivery.Sections AS s
             WHERE s.Status = @OpenSection
               AND s.TermId = (SELECT TOP (1) t.Id
                               FROM delivery.AcademicTerms AS t
                               WHERE t.Status = @CurrentTerm
                               ORDER BY t.StartDate DESC)) AS OpenSections,
            (SELECT COUNT(*)
             FROM finance.Invoices AS i
             WHERE i.Status IN @UnpaidStatuses AND i.PaidAmount < i.TotalAmount) AS UnpaidInvoices
        """,
        new
        {
            ActiveUser = ActiveUserStatus,
            OpenSection = OpenSectionStatus,
            CurrentTerm = CurrentTermStatus,
            UnpaidStatuses = unpaidInvoiceStatuses
        });

    Console.WriteLine($"{dashboard.ActiveStudents} | {dashboard.OpenSections} | {dashboard.UnpaidInvoices}");
}

// D05
// What is wrong with the old code? 
//it sends one  query for the section, then 2 more quieries for every sections,
//and each trip waits for the network. on a local machine the database is on the
//same maching, so the cost is almost nothing, but in contrast in production the
//server is far and every new section in the terms adds two more trips.
//the fix: one query, Join Brings the course, and GROUP BY counts the students
//in the database.
// 
Title("D05", "Section list page: old and new version");
var currentTermId = await GetCurrentTermIdAsync();

var stopwatch = Stopwatch.StartNew();
await PrintSectionsOldAsync();
var oldTime = stopwatch.ElapsedMilliseconds;

stopwatch.Restart();
await PrintSectionsNewAsync();
var newTime = stopwatch.ElapsedMilliseconds;

Console.WriteLine($"old version took {oldTime} ms");
Console.WriteLine($"new version took {newTime} ms");

async Task<int> GetCurrentTermIdAsync()
{
    using var connection = new SqlConnection(connectionString);
    return await connection.QueryFirstAsync<int>(
        "SELECT TOP (1) Id FROM delivery.AcademicTerms WHERE Status = @Status ORDER BY StartDate DESC",
        new { Status = CurrentTermStatus });
}

async Task PrintSectionsOldAsync()
{
    // currentTermId = the newest term with Status = 1
    using var connection = new SqlConnection(connectionString);
    var sections = await connection.QueryAsync<Section>(
        "SELECT * FROM delivery.Sections WHERE TermId = @TermId",
        new { TermId = currentTermId });
    foreach (var section in sections)
    {
        var course = await connection.QueryFirstAsync<Course>(
            "SELECT * FROM academic.Courses WHERE Id = @Id",
            new { Id = section.CourseId });
        var students = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM delivery.Enrollments WHERE SectionId = @Id",
            new { Id = section.Id });
        Console.WriteLine($"{section.SectionCode} | {course.Code} | {course.Title} | {students}");
    }
}

async Task PrintSectionsNewAsync()
{
    // LEFT JOIN keeps the sections with no students: COUNT(e.Id) is 0 for them.
    using var connection = new SqlConnection(connectionString);
    var sections = await connection.QueryAsync<SectionRow>(
        """
        SELECT s.SectionCode, c.Code AS CourseCode, c.Title AS CourseTitle, COUNT(e.Id) AS Students
        FROM delivery.Sections AS s
        JOIN academic.Courses AS c ON c.Id = s.CourseId
        LEFT JOIN delivery.Enrollments AS e ON e.SectionId = s.Id
        WHERE s.TermId = @TermId
        GROUP BY s.Id, s.SectionCode, c.Code, c.Title
        ORDER BY s.Id
        """,
        new { TermId = currentTermId });

    foreach (var section in sections)
        Console.WriteLine($"{section.SectionCode} | {section.CourseCode} | {section.CourseTitle} | {section.Students}");
}

// D06
// How did Dapper know where the Course columns start?
// When the spliton is not given, Dapper uses "id", the SELECT lists the section
// columns first and then starts the course columns with c.id so Dapper begins
// the course object at that second Id, 
// CourseId doesnt confuse it and make things much clear. because the column
// name must be exactly "Id".
Title("D06", "Sections of the current term with their course");
await PrintSectionsWithCourseAsync();

async Task PrintSectionsWithCourseAsync()
{
    using var connection = new SqlConnection(connectionString);
    var sections = await connection.QueryAsync<Section, Course, Section>(
        """
        SELECT s.Id, s.CourseId, s.TermId, s.SectionCode,
               c.Id, c.Code, c.Title, c.CreditHours
        FROM delivery.Sections AS s
        JOIN academic.Courses AS c ON c.Id = s.CourseId
        WHERE s.TermId = @TermId
        ORDER BY s.Id
        """,
        (section, course) =>
        {
            section.Course = course;
            return section;
        },
        new { TermId = currentTermId });

    foreach (var section in sections)
        Console.WriteLine($"{section.SectionCode} → {section.Course!.Title}");
}

// D07
// What happens without splitOn?
// Dapper looks for  a columsn named "id" to start thhe student aprt and the
// user part. Then only Id here is the first column, which alerady belongs to
// the invoice, so Dapper find no place to split and throws an Exception.
//
Title("D07", "The 10 biggest unpaid invoices of the current term");
await PrintBiggestUnpaidInvoicesAsync();

async Task PrintBiggestUnpaidInvoicesAsync()
{
    using var connection = new SqlConnection(connectionString);
    var invoices = await connection.QueryAsync<Invoice, StudentProfile, User, Invoice>(
        """
        SELECT TOP (10)
               i.Id, i.InvoiceNumber, i.TotalAmount, i.PaidAmount,
               sp.StudentNumber,
               u.FirstName, u.LastName, u.Email
        FROM finance.Invoices AS i
        JOIN [identity].StudentProfiles AS sp ON sp.Id = i.StudentId
        JOIN [identity].Users AS u ON u.Id = sp.UserId
        WHERE i.TermId = @TermId AND i.Status IN @UnpaidStatuses AND i.PaidAmount < i.TotalAmount
        ORDER BY i.TotalAmount - i.PaidAmount DESC, i.Id
        """,
        (invoice, student, user) =>
        {
            student.User = user;
            invoice.Student = student;
            return invoice;
        },
        new { TermId = currentTermId, UnpaidStatuses = unpaidInvoiceStatuses },
        splitOn: "StudentNumber,FirstName");

    foreach (var invoice in invoices)
    {
        var student = invoice.Student!;
        var user = student.User!;
        Console.WriteLine($"{invoice.InvoiceNumber} | {student.StudentNumber} | {user.FirstName} {user.LastName} | {user.Email} | {invoice.Remaining:#,0.##}");
    }
}

// D08
Title("D08", "Pay the oldest unpaid invoice");
await TryPaymentsAsync();

async Task TryPaymentsAsync()
{
    var invoice = await FindOldestUnpaidInvoiceAsync();
    if (invoice is null)
    {
        Console.WriteLine("there is no unpaid invoice");
        return;
    }

    await PayAsync("pay 500", invoice, 500);
    await PayAsync("pay too much", invoice, await GetRemainingAsync(invoice.Id) + 1);
    await PayAsync("pay 0", invoice, 0);
    await PayAsync("pay the rest", invoice, await GetRemainingAsync(invoice.Id));
}

async Task<Invoice?> FindOldestUnpaidInvoiceAsync()
{
    using var connection = new SqlConnection(connectionString);
    return await connection.QueryFirstOrDefaultAsync<Invoice>(
        """
        SELECT TOP (1) Id, InvoiceNumber, TotalAmount, PaidAmount
        FROM finance.Invoices
        WHERE Status IN @UnpaidStatuses AND PaidAmount < TotalAmount
        ORDER BY IssuedAtUtc, Id
        """,
        new { UnpaidStatuses = unpaidInvoiceStatuses });
}

async Task<decimal> GetRemainingAsync(long invoiceId)
{
    using var connection = new SqlConnection(connectionString);
    return await connection.ExecuteScalarAsync<decimal>(
        "SELECT TotalAmount - PaidAmount FROM finance.Invoices WHERE Id = @Id",
        new { Id = invoiceId });
}

async Task PayAsync(string attempt, Invoice invoice, decimal amount)
{
    if (amount <= 0)
    {
        Console.WriteLine($"{attempt} | rejected: amount must be more than 0");
        return;
    }

    using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();

    using var transaction = connection.BeginTransaction();

    var paymentId = await connection.ExecuteScalarAsync<long>(
        """
        INSERT INTO finance.Payments (InvoiceId, PaymentMethodId, Amount, PaidAtUtc, CreatedByUserId, Kind, Status)
        OUTPUT INSERTED.Id
        SELECT @InvoiceId,
               (SELECT pm.Id FROM ref.PaymentMethods AS pm WHERE pm.Code = @MethodCode),
               @Amount,
               SYSUTCDATETIME(),
               (SELECT TOP (1) p.CreatedByUserId FROM finance.Payments AS p ORDER BY p.Id DESC),
               @Kind,
               @Status
        """,
        new
        {
            InvoiceId = invoice.Id,
            MethodCode = "CASH",
            Amount = amount,
            Kind = PaymentKind,
            Status = CompletedPaymentStatus
        },
        transaction);

    var updatedRows = await connection.ExecuteAsync(
        """
        UPDATE finance.Invoices
        SET PaidAmount = PaidAmount + @Amount
        WHERE Id = @Id AND TotalAmount - PaidAmount >= @Amount
        """,
        new { invoice.Id, Amount = amount },
        transaction);

    if (updatedRows == 0)
    {
        await transaction.RollbackAsync();
        var payments = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Payments WHERE InvoiceId = @InvoiceId",
            new { InvoiceId = invoice.Id });
        Console.WriteLine($"{attempt} | rolled back: payment is more than the remaining amount (payments still {payments})");
        return;
    }

    var remaining = await connection.ExecuteScalarAsync<decimal>(
        "SELECT TotalAmount - PaidAmount FROM finance.Invoices WHERE Id = @Id",
        new { invoice.Id },
        transaction);

    if (remaining == 0)
    {
        await connection.ExecuteAsync(
            "UPDATE finance.Invoices SET Status = @Paid WHERE Id = @Id",
            new { Paid = PaidInvoiceStatus, invoice.Id },
            transaction);
    }

    await transaction.CommitAsync();

    Console.WriteLine(remaining == 0
        ? $"{attempt} | payment {paymentId} recorded, invoice {invoice.InvoiceNumber} is fully paid"
        : $"{attempt} | payment {paymentId} recorded, remaining {remaining:#,0.##} EGP");
}

// D09
Title("D09", "CS101 per term");
await PrintCourseStatsAsync("CS101");

async Task PrintCourseStatsAsync(string courseCode)
{
    using var connection = new SqlConnection(connectionString);
    var terms = await connection.QueryAsync<TermStats>(
        """
        SELECT t.TermCode,
               COUNT(*) AS Enrolled,
               SUM(CASE WHEN es.Code = @Completed THEN 1 ELSE 0 END) AS Completed,
               SUM(CASE WHEN es.Code = @Failed THEN 1 ELSE 0 END) AS Failed,
               AVG(e.FinalScore) AS AverageScore
        FROM delivery.Enrollments AS e
        JOIN ref.EnrollmentStatuses AS es ON es.Id = e.EnrollmentStatusId
        JOIN delivery.Sections AS s ON s.Id = e.SectionId
        JOIN delivery.AcademicTerms AS t ON t.Id = s.TermId
        JOIN academic.Courses AS c ON c.Id = s.CourseId
        WHERE c.Code = @CourseCode
        GROUP BY t.Id, t.TermCode, t.StartDate
        HAVING COUNT(*) >= @MinimumEnrollments
        ORDER BY t.StartDate
        """,
        new { CourseCode = courseCode, Completed = "COMPLETED", Failed = "FAILED", MinimumEnrollments = 20 });

    // A term that is still running has no final scores yet: show "-" for its average.
    foreach (var term in terms)
        Console.WriteLine($"{term.TermCode} | {term.Enrolled} | {term.Completed} | {term.Failed} | {term.AverageScore?.ToString("0.00") ?? "-"}");
}

// D10
Title("D10", "Retire old courses");
string[] retiredCodes = ["CS999", "OLD101", "OLD102"];
await RetireCoursesAsync("first", retiredCodes);
await RetireCoursesAsync("second", retiredCodes);

async Task RetireCoursesAsync(string run, string[] codes)
{
    using var connection = new SqlConnection(connectionString);
    var retired = await connection.ExecuteAsync(
        "UPDATE academic.Courses SET IsActive = 0 WHERE Code IN @Codes AND IsActive = 1",
        new { Codes = codes });
    Console.WriteLine($"{run} | {retired} {(retired == 1 ? "course" : "courses")} retired");
}

// B01
// RepoDb is written with its full name here: "using RepoDb;" would clash with Dapper,
// because both libraries have extension methods called QueryAsync and ExecuteScalarAsync.
Title("B01", "Bulk update of GPA and emergency phone");
await ImportStudentUpdatesAsync();

async Task ImportStudentUpdatesAsync()
{
    RepoDb.SqlServerGlobalConfiguration.UseSqlServer(RepoDb.GlobalConfiguration.Setup());
    using var connection = new SqlConnection(connectionString);

    var currentGpas = (await connection.QueryAsync<(string StudentNumber, decimal? CurrentGpa)>(
            "SELECT StudentNumber, CurrentGpa FROM [identity].StudentProfiles"))
        .ToDictionary(student => student.StudentNumber, student => student.CurrentGpa, StringComparer.OrdinalIgnoreCase);
    var existingNumbers = currentGpas.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    int rowsInFile = 0, unknownStudents = 0, invalidGpas = 0, duplicates = 0;
    var updates = new Dictionary<string, (decimal? Gpa, string? Phone)>(StringComparer.OrdinalIgnoreCase);

    using var workbook = new XLWorkbook(Path.Combine(AppContext.BaseDirectory, "student-updates.xlsx"));

    foreach (var row in workbook.Worksheet("Students").RowsUsed().Skip(1))
    {
        rowsInFile++;
        var studentNumber = row.Cell(1).GetString().Trim();
        var gpaText = row.Cell(2).GetString().Trim();
        var phone = row.Cell(3).GetString().Trim();

        if (!existingNumbers.Contains(studentNumber))
        {
            unknownStudents++;
            Console.WriteLine($"row {row.RowNumber()} rejected: unknown student number {studentNumber}");
            continue;
        }

        var gpa = currentGpas[studentNumber];
        if (gpaText.Length > 0)
        {
            if (!decimal.TryParse(gpaText, NumberStyles.Number, CultureInfo.InvariantCulture, out var newGpa) || newGpa is < 0 or > 4)
            {
                invalidGpas++;
                Console.WriteLine($"row {row.RowNumber()} rejected: invalid GPA {gpaText}");
                continue;
            }

            gpa = newGpa;
        }

        if (updates.ContainsKey(studentNumber))
            duplicates++;
        updates[studentNumber] = (gpa, phone.Length == 0 ? null : phone);
    }

    var table = new DataTable();
    table.Columns.Add("StudentNumber", typeof(string));
    table.Columns.Add("CurrentGpa", typeof(decimal));
    table.Columns.Add("EmergencyContactPhone", typeof(string));
    foreach (var (studentNumber, update) in updates)
        table.Rows.Add(studentNumber, (object?)update.Gpa ?? DBNull.Value, (object?)update.Phone ?? DBNull.Value);

    await connection.OpenAsync();
    using var transaction = connection.BeginTransaction();
    var updatedRows = await RepoDb.SqlConnectionExtension.BulkUpdateAsync(
        connection,
        "identity.StudentProfiles",
        table,
        qualifiers: RepoDb.Field.From("StudentNumber"),
        bulkCopyTimeout: 300,
        transaction: transaction);
    await transaction.CommitAsync();

    Console.WriteLine($"Rows in file | {rowsInFile:N0}");
    Console.WriteLine($"Rejected | {unknownStudents + invalidGpas} ({unknownStudents} unknown student number, {invalidGpas} invalid GPA)");
    Console.WriteLine($"Duplicates removed | {duplicates}");
    Console.WriteLine($"Sent to database | {table.Rows.Count:N0}");
    Console.WriteLine($"Updated in database | {updatedRows:N0}");
}

static void Title(string number, string text)
{
    Console.WriteLine();
    Console.WriteLine($"=== {number} · {text} ===");
}
