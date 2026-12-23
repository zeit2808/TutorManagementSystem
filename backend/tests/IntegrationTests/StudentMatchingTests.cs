using TutorManagement.Modules.Academics.Application.Teaching;
using TutorManagement.Modules.Academics.Domain.Teaching;

namespace TutorManagement.IntegrationTests;

/// <summary>When a student joining by link is taken for a profile the center made by hand.</summary>
public sealed class StudentMatchingTests
{
    private const string Phone = "+84912345678";
    private const string OtherPhone = "+84987654321";

    [Theory]
    [InlineData("Nguyễn Thị T", "Lê Hoa", Phone, false, true, StudentDuplicateReason.SameName)]
    [InlineData("Nguyễn Thị T", "Nguyễn Văn D", OtherPhone, false, true, StudentDuplicateReason.SameName)]
    [InlineData("nguyen  thi t", "NGUYEN VAN D", OtherPhone, false, true, StudentDuplicateReason.SameName)]
    [InlineData("Nguyễn Thị T", "Lê Hoa", OtherPhone, true, true, StudentDuplicateReason.SameName)]
    [InlineData("Nguyễn Thị T", "Lê Hoa", OtherPhone, false, false, StudentDuplicateReason.SameName)]
    [InlineData("Nguyễn Văn K", "Lê Hoa", Phone, false, false, StudentDuplicateReason.SamePhone)]
    [InlineData("Nguyễn Văn K", "Nguyễn Văn D", Phone, true, false, StudentDuplicateReason.SamePhone)]
    public void The_student_name_plus_one_more_sign_is_the_same_student(string fullName, string parentName, string phone,
        bool inClass, bool same, StudentDuplicateReason reason)
    {
        var profile = new StudentMatchRow(Guid.NewGuid(), "HS-000001", "Nguyễn Thị T", "Nguyễn Văn D", Phone, inClass);
        Assert.Equal(new StudentMatch(profile.Id, same, reason),
            StudentMatching.Find([profile], fullName, parentName, phone));
    }

    [Fact]
    public void The_parent_name_alone_or_missing_contacts_match_nothing_and_the_strongest_match_wins()
    {
        var bare = new StudentMatchRow(Guid.NewGuid(), "HS-000001", "Trần Nam", null, null);
        var real = new StudentMatchRow(Guid.NewGuid(), "HS-000002", "Trần Nam", "Trần Bố", Phone);
        Assert.Null(StudentMatching.Find([real], "Lê An", "Trần Bố", OtherPhone));
        Assert.False(StudentMatching.Find([bare], "Trần Nam", null, null)!.IsSameStudent);
        Assert.Equal(real.Id, StudentMatching.Find([bare, real], "Trần Nam", "Khác", Phone)!.StudentId);
    }

    [Theory]
    [InlineData("  Đặng  Thị Hoà ", "dang thi hoa")]
    [InlineData("ĐẶNG THỊ HÒA", "dang thi hoa")]
    [InlineData(null, "")]
    public void Name_keys_ignore_case_spaces_and_marks(string? name, string key) =>
        Assert.Equal(key, StudentMatching.NameKey(name));
}
