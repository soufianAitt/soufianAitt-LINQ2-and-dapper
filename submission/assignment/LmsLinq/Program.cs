using System.Globalization;
using System.Text;
using LmsLinq.Data;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

var db = LmsDb.CreateSeeded(seed: 42);

// Q01
Title("Q01", "AI courses ready to teach");
var readyAiCourses = db.CourseList
    .Where(course => course.Department.Code == "AI" && course.IsActive && course.CreditHours >= 3)
    .Select(course => new
    {
        course.Code,
        course.Title,
        course.CreditHours,
        PublishedModules = course.Modules.Count(module => module.IsPublished)
    })
    .Where(course => course.PublishedModules > 0)
    .OrderByDescending(course => course.CreditHours)
    .ThenBy(course => course.Title);

foreach (var course in readyAiCourses)
    Console.WriteLine($"{course.Code} | {course.Title} | {course.CreditHours:0.##} | {course.PublishedModules}");

// Q02
Title("Q02", "Who teaches CS courses in 2026-SPRING");
var csTeachers = db.SectionList
    .Where(section => section.Course.Department.Code == "CS" && section.Term.TermCode == "2026-SPRING")
    .SelectMany(
        section => section.Instructors,
        (section, assignment) => new { section.CourseId, assignment.Instructor })
    .GroupBy(teaching => teaching.Instructor)
    .Select(teacher => new
    {
        Name = $"{teacher.Key.User.FirstName} {teacher.Key.User.LastName}",
        teacher.Key.AcademicTitle,
        Sections = teacher.Count(),
        DifferentCourses = teacher.Select(teaching => teaching.CourseId).Distinct().Count()
    })
    .OrderByDescending(teacher => teacher.Sections)
    .ThenBy(teacher => teacher.Name);

foreach (var teacher in csTeachers)
    Console.WriteLine($"{teacher.Name} | {teacher.AcademicTitle} | {teacher.Sections} | {teacher.DifferentCourses}");

// Q03
Title("Q03", "Average final score per term and department (50+ graded)");
var termDepartmentScores = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore.HasValue)
    .GroupBy(enrollment => new
    {
        enrollment.Section.Term.TermCode,
        enrollment.Section.Term.StartDate,
        Department = enrollment.Section.Course.Department.Code
    })
    .Where(scores => scores.Count() >= 50)
    .Select(scores => new
    {
        scores.Key.TermCode,
        scores.Key.StartDate,
        scores.Key.Department,
        Graded = scores.Count(),
        AverageScore = scores.Average(enrollment => enrollment.FinalScore!.Value)
    })
    .OrderBy(row => row.StartDate)
    .ThenByDescending(row => row.AverageScore);

foreach (var row in termDepartmentScores)
    Console.WriteLine($"{row.TermCode} | {row.Department} | {row.Graded} | {row.AverageScore:0.00}");

// Q04
Title("Q04", "Students who owe more than 15,000 EGP");
var bigDebts = db.InvoiceList
    .AggregateBy(
        invoice => invoice.StudentId,
        seed: (Invoices: 0, Owed: 0m),
        (total, invoice) => (Invoices: total.Invoices + 1, Owed: total.Owed + invoice.TotalAmount - invoice.PaidAmount))
    .Where(debt => debt.Value.Owed > 15_000)
    .Join(
        db.StudentList,
        debt => debt.Key,
        student => student.Id,
        (debt, student) => new
        {
            student.StudentNumber,
            Name = $"{student.User.FirstName} {student.User.LastName}",
            debt.Value.Invoices,
            debt.Value.Owed
        })
    .OrderByDescending(debt => debt.Owed)
    .ThenBy(debt => debt.StudentNumber);

foreach (var debt in bigDebts)
    Console.WriteLine($"{debt.StudentNumber} | {debt.Name} | {debt.Invoices} | {debt.Owed:N0}");

// Q05
Title("Q05", "Billed and collected per term");
var termBilling = db.AcademicTermList
    .LeftJoin(
        db.InvoiceList,
        term => term.Id,
        invoice => invoice.TermId,
        (term, invoice) => new { Term = term, Invoice = invoice })
    .GroupBy(row => row.Term)
    .OrderBy(rows => rows.Key.StartDate)
    .Select(rows => new
    {
        rows.Key.TermCode,
        Invoices = rows.Count(row => row.Invoice != null),
        Billed = rows.Sum(row => row.Invoice?.TotalAmount ?? 0),
        Collected = rows.Sum(row => row.Invoice?.PaidAmount ?? 0)
    });

foreach (var term in termBilling)
    Console.WriteLine($"{term.TermCode} | {term.Invoices} | {term.Billed:N0} | {term.Collected:N0}");

// Q06
Title("Q06", "Failed a course, then passed it in a later term");
var recoveredStudents = db.EnrollmentList
    .Where(failed => failed.EnrollmentStatus.Code == "FAILED")
    .Join(
        db.EnrollmentList.Where(passed => passed.EnrollmentStatus.Code == "COMPLETED"),
        failed => new { failed.StudentId, failed.Section.CourseId },
        passed => new { passed.StudentId, passed.Section.CourseId },
        (failed, passed) => new { Failed = failed, Passed = passed })
    .Where(retake => retake.Passed.Section.Term.StartDate > retake.Failed.Section.Term.StartDate)
    .Select(retake => new
    {
        retake.Failed.Student.StudentNumber,
        CourseCode = retake.Failed.Section.Course.Code,
        FailedTerm = retake.Failed.Section.Term,
        PassedTerm = retake.Passed.Section.Term,
        PassingScore = retake.Passed.FinalScore
    })
    .OrderBy(retake => retake.StudentNumber)
    .ThenBy(retake => retake.CourseCode)
    .ThenBy(retake => retake.FailedTerm.StartDate)
    .ThenBy(retake => retake.PassedTerm.StartDate)
    .DistinctBy(retake => (retake.StudentNumber, retake.CourseCode));

foreach (var retake in recoveredStudents)
    Console.WriteLine($"{retake.StudentNumber} | {retake.CourseCode} | {retake.FailedTerm.TermCode} | {retake.PassedTerm.TermCode} | {retake.PassingScore:0.00}");

// Q07
Title("Q07", "Required courses S202000001 has not completed");
var completedCourseIds = db.EnrollmentList
    .Where(enrollment => enrollment.Student.StudentNumber == "S202000001"
                      && enrollment.EnrollmentStatus.Code == "COMPLETED")
    .Select(enrollment => enrollment.Section.CourseId);

var missingCourses = db.ProgramMembershipList
    .Where(membership => membership.Student.StudentNumber == "S202000001"
                      && membership.IsActive && !membership.IsDeleted)
    .SelectMany(membership => membership.Program.ProgramCourses)
    .Where(programCourse => programCourse.IsRequired)
    .ExceptBy(completedCourseIds, programCourse => programCourse.CourseId)
    .OrderBy(programCourse => programCourse.RecommendedTerm)
    .ThenBy(programCourse => programCourse.Course.Code);

foreach (var programCourse in missingCourses)
    Console.WriteLine($"{programCourse.RecommendedTerm} | {programCourse.Course.Code} | {programCourse.Course.Title}");

// Q08
Title("Q08", "Who to e-mail about the busiest 2026-SPRING section");
var busiestSection = db.SectionList
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .MaxBy(section => section.Enrollments.Count)!;

var mailingList = busiestSection.Instructors
    .Select(assignment => new { Role = "Instructor", assignment.Instructor.User.Email })
    .UnionBy(
        busiestSection.Enrollments
            .Where(enrollment => enrollment.EnrollmentStatus.Code == "ENROLLED")
            .Select(enrollment => new { Role = "Student", enrollment.Student.User.Email }),
        person => person.Email)
    .OrderBy(person => person.Role)
    .ThenBy(person => person.Email);

foreach (var person in mailingList)
    Console.WriteLine($"{busiestSection.SectionCode} | {person.Role} | {person.Email}");

// Q09
Title("Q09", "Enrolled in a CS course without its prerequisite");
var completedScores = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatus.Code == "COMPLETED" && enrollment.FinalScore.HasValue)
    .ToLookup(
        enrollment => (enrollment.StudentId, enrollment.Section.CourseId),
        enrollment => enrollment.FinalScore!.Value);

var missingPrerequisites = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Term.TermCode == "2026-SPRING"
                      && enrollment.EnrollmentStatus.Code == "ENROLLED"
                      && enrollment.Section.Course.Department.Code == "CS")
    .SelectMany(
        enrollment => enrollment.Section.Course.Prerequisites,
        (enrollment, prerequisite) => new { Enrollment = enrollment, Prerequisite = prerequisite })
    .Where(row => !completedScores[(row.Enrollment.StudentId, row.Prerequisite.PrerequisiteCourseId)]
        .Any(score => score >= row.Prerequisite.MinimumGradePercent))
    .Select(row => new
    {
        row.Enrollment.Student.StudentNumber,
        EnrolledCourse = row.Enrollment.Section.Course.Code,
        MissingPrerequisite = row.Prerequisite.PrerequisiteCourse.Code,
        row.Prerequisite.MinimumGradePercent
    })
    .OrderBy(row => row.EnrolledCourse)
    .ThenBy(row => row.StudentNumber);

foreach (var row in missingPrerequisites)
    Console.WriteLine($"{row.StudentNumber} | {row.EnrolledCourse} | {row.MissingPrerequisite} | {row.MinimumGradePercent:0.##}");

// Q10
Title("Q10", "Over-capacity sections this term");
var springSections = db.SectionList
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .ToDictionary(section => section.Id);

var overCapacitySections = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatus.CountsTowardCapacity
                      && springSections.ContainsKey(enrollment.SectionId))
    .CountBy(enrollment => enrollment.SectionId)
    .Select(seats => new { Section = springSections[seats.Key], Enrolled = seats.Value })
    .Where(row => row.Enrolled > row.Section.Capacity)
    .OrderByDescending(row => row.Enrolled - row.Section.Capacity)
    .ThenBy(row => row.Section.SectionCode);

foreach (var row in overCapacitySections)
    Console.WriteLine($"{row.Section.SectionCode} | {row.Section.Course.Code} | {row.Section.Capacity} | {row.Enrolled} | {row.Enrolled - row.Section.Capacity}");

// Q11
Title("Q11", "CS grade distribution in 2025-SPRING");
var csGrades = db.EnrollmentList
    .Where(enrollment => enrollment.FinalGrade != null
                      && enrollment.Section.Course.Department.Code == "CS"
                      && enrollment.Section.Term.TermCode == "2025-SPRING")
    .CountBy(enrollment => enrollment.FinalGrade!)
    .ToList();

var csGradedTotal = csGrades.Sum(grade => grade.Value);

foreach (var grade in csGrades.OrderBy(grade => grade.Key))
    Console.WriteLine($"{grade.Key} | {grade.Value} | {100.0 * grade.Value / csGradedTotal:0.0}%");

// Q12
Title("Q12", "Study path of every active program");
var studyPaths = db.ProgramList
    .Where(program => program.IsActive && !program.IsDeleted)
    .OrderBy(program => program.Code)
    .Select(program => new
    {
        program.Code,
        Path = program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired)
            .OrderBy(programCourse => programCourse.RecommendedTerm)
            .ThenBy(programCourse => programCourse.Course.Code)
            .Take(5)
            .Select(programCourse => programCourse.Course.Code)
            .Aggregate((path, courseCode) => $"{path} → {courseCode}")
    });

foreach (var program in studyPaths)
    Console.WriteLine($"{program.Code} | {program.Path}");

// Q13
Title("Q13", "Busiest and quietest section of each CS course");
var csCourseSections = db.SectionList
    .Where(section => section.Course.Department.Code == "CS" && section.Term.TermCode == "2026-SPRING")
    .Select(section => new
    {
        CourseCode = section.Course.Code,
        section.SectionCode,
        Students = section.Enrollments.Count
    })
    .GroupBy(section => section.CourseCode)
    .Where(sections => sections.Count() > 1)
    .OrderBy(sections => sections.Key)
    .Select(sections => new
    {
        CourseCode = sections.Key,
        Busiest = sections.MaxBy(section => section.Students)!,
        Quietest = sections.MinBy(section => section.Students)!
    });

foreach (var course in csCourseSections)
    Console.WriteLine($"{course.CourseCode} | {course.Busiest.SectionCode} | {course.Busiest.Students} | {course.Quietest.SectionCode} | {course.Quietest.Students}");

// Q14
// Chunk(40) cuts the sorted list into halls; the last hall takes what is left.
Title("Q14", "CS101 final exam seating");
var examHalls = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Course.Code == "CS101"
                      && enrollment.Section.Term.TermCode == "2026-SPRING"
                      && enrollment.EnrollmentStatus.Code == "ENROLLED")
    .Select(enrollment => enrollment.Student)
    .OrderBy(student => student.User.LastName)
    .ThenBy(student => student.User.FirstName)
    .Chunk(40)
    .Select((seats, hallIndex) => new
    {
        Hall = hallIndex + 1,
        SeatsUsed = seats.Length,
        First = seats.First().StudentNumber,
        Last = seats.Last().StudentNumber
    });

foreach (var hall in examHalls)
    Console.WriteLine($"Hall {hall.Hall} | {hall.SeatsUsed} | {hall.First} | {hall.Last}");

// Q15
Title("Q15", "GPA leaderboard: page 3, then rank 100");
const int pageNumber = 3;
const int pageSize = 10;

var leaderboard = db.StudentList
    .Where(student => student.CurrentGpa.HasValue)
    .OrderByDescending(student => student.CurrentGpa)
    .ThenBy(student => student.StudentNumber)
    .Index()
    .Select(entry => new
    {
        Rank = entry.Index + 1,
        entry.Item.StudentNumber,
        Name = $"{entry.Item.User.FirstName} {entry.Item.User.LastName}",
        entry.Item.CurrentGpa
    })
    .ToList();

foreach (var student in leaderboard.Skip((pageNumber - 1) * pageSize).Take(pageSize))
    Console.WriteLine($"{student.Rank} | {student.StudentNumber} | {student.Name} | {student.CurrentGpa:0.00}");

var rank100 = leaderboard.ElementAtOrDefault(99);
Console.WriteLine(rank100 is null
    ? "Nobody is at rank 100"
    : $"{rank100.Rank} | {rank100.StudentNumber} | {rank100.Name} | {rank100.CurrentGpa:0.00}");

// Q16
// Zip pairs every term with the one after it, so 4 terms give 3 changes.
Title("Q16", "Score trend of the most graded course");
var mostGradedCourse = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore.HasValue)
    .GroupBy(enrollment => enrollment.Section.Course)
    .MaxBy(enrollments => enrollments.Count())!;

var lastFourTerms = mostGradedCourse
    .GroupBy(enrollment => enrollment.Section.Term)
    .OrderBy(enrollments => enrollments.Key.StartDate)
    .Select(enrollments => new
    {
        enrollments.Key.TermCode,
        AverageScore = enrollments.Average(enrollment => enrollment.FinalScore!.Value)
    })
    .TakeLast(4)
    .ToList();

var scoreTrend = lastFourTerms.Zip(
    lastFourTerms.Skip(1),
    (previous, current) => new
    {
        current.TermCode,
        current.AverageScore,
        Change = current.AverageScore - previous.AverageScore
    });

foreach (var term in scoreTrend)
    Console.WriteLine($"{mostGradedCourse.Key.Code} | {term.TermCode} | {term.AverageScore:0.00} | {term.Change:+0.00;-0.00;0.00}");

// Q17
Title("Q17", "Paid by mobile wallet but still have open invoices");
var walletStudentIds = db.PaymentList
    .Where(payment => payment.PaymentMethod.Code == "WALLET")
    .Select(payment => payment.Invoice.StudentId)
    .ToHashSet();

var walletStudentsWithDebt = db.StudentList
    .Where(student => walletStudentIds.Contains(student.Id))
    .Select(student => new
    {
        student.StudentNumber,
        Name = $"{student.User.FirstName} {student.User.LastName}",
        OpenInvoices = student.Invoices.Count(invoice => invoice.PaidAmount < invoice.TotalAmount),
        Remaining = student.Invoices.Sum(invoice => invoice.TotalAmount - invoice.PaidAmount)
    })
    .Where(student => student.OpenInvoices > 0)
    .OrderByDescending(student => student.Remaining)
    .ThenBy(student => student.StudentNumber);

foreach (var student in walletStudentsWithDebt)
    Console.WriteLine($"{student.StudentNumber} | {student.Name} | {student.OpenInvoices} | {student.Remaining:N0}");

// Q18
Title("Q18", "Students whose latest enrollment was dropped or withdrawn");
var atRiskStudents = db.EnrollmentList
    .OrderByDescending(enrollment => enrollment.EnrolledAtUtc)
    .ThenByDescending(enrollment => enrollment.Id)
    .DistinctBy(enrollment => enrollment.StudentId)
    .Where(enrollment => enrollment.EnrollmentStatus.Code is "DROPPED" or "WITHDRAWN")
    .OrderBy(enrollment => enrollment.Student.StudentNumber);

foreach (var enrollment in atRiskStudents)
    Console.WriteLine($"{enrollment.Student.StudentNumber} | {enrollment.Section.Course.Code} | {enrollment.EnrollmentStatus.Name} | {enrollment.EnrolledAtUtc:yyyy-MM-dd}");

// Q19
Title("Q19", "The 10 hardest multiple-choice questions");
var hardestQuestions = db.AttemptAnswerList
    .Where(answer => answer.SelectedChoice != null)
    .GroupBy(answer => answer.Question)
    .Select(answers => new
    {
        Question = answers.Key,
        Answers = answers.Count(),
        CorrectPercent = 100.0 * answers.Count(answer => answer.SelectedChoice!.IsCorrect) / answers.Count()
    })
    .Where(row => row.Answers >= 50)
    .OrderBy(row => row.CorrectPercent)
    .ThenBy(row => row.Question.Id)
    .Take(10);

foreach (var row in hardestQuestions)
    Console.WriteLine($"{row.Question.Id} | {(row.Question.Prompt.Length > 30 ? row.Question.Prompt[..30] + "…" : row.Question.Prompt)} | {row.Answers} | {row.CorrectPercent:0.0}%");

// Q20
Title("Q20", "Students who passed every required first-term course");
var firstTermFinishers = db.ProgramMembershipList
    .Where(membership => membership.IsActive && !membership.IsDeleted)
    .Select(membership => new
    {
        membership.Program,
        membership.Student,
        FirstTermCourses = membership.Program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired && programCourse.RecommendedTerm == 1)
            .Select(programCourse => programCourse.Course)
            .ToList()
    })
    .Where(row => row.FirstTermCourses.Count > 0
               && row.FirstTermCourses.All(course => row.Student.Enrollments
                   .Any(enrollment => enrollment.Section.CourseId == course.Id
                                   && enrollment.EnrollmentStatus.Code == "COMPLETED"
                                   && enrollment.FinalScore >= course.PassingScore)))
    .OrderBy(row => row.Program.Code)
    .ThenBy(row => row.Student.StudentNumber);

foreach (var row in firstTermFinishers)
    Console.WriteLine($"{row.Program.Code} | {row.Student.StudentNumber} | {row.Student.User.FirstName} {row.Student.User.LastName} | {row.FirstTermCourses.Count}");

static void Title(string number, string text)
{
    Console.WriteLine();
    Console.WriteLine($"=== {number} · {text} ===");
}
