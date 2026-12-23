using System.Globalization;
using System.Text;
using TutorManagement.Modules.Academics.Domain.Teaching;

namespace TutorManagement.Modules.Academics.Application.Teaching;

/// <summary>What is needed of an existing profile to tell whether it is the student at hand.</summary>
public sealed record StudentMatchRow(Guid Id, string Code, string FullName, string? ParentName, string? ParentPhone,
    bool InClass = false);

/// <summary>IsSameStudent: strong enough to refuse a second profile; otherwise only a hint for the center.</summary>
public sealed record StudentMatch(Guid StudentId, bool IsSameStudent, StudentDuplicateReason Reason);

/// <summary>
/// Compares a student with the profiles a center made by hand. One matching field proves nothing (siblings share a
/// phone, names repeat), so a match needs the student's name plus one more sign: the parent's phone, the parent's
/// name or a seat in the same class. The name alone or the phone alone is a hint; the parent's name alone is ignored.
/// </summary>
public static class StudentMatching
{
    public static StudentMatch? Find(IEnumerable<StudentMatchRow> profiles, string fullName, string? parentName,
        string? parentPhone)
    {
        var name = NameKey(fullName);
        var parent = NameKey(parentName);
        StudentMatch? sameName = null, samePhone = null;
        foreach (var row in profiles.OrderBy(x => x.Code, StringComparer.Ordinal))
        {
            var phoneMatches = parentPhone is not null && row.ParentPhone == parentPhone;
            if (NameKey(row.FullName) == name)
            {
                if (phoneMatches || row.InClass || (parent.Length > 0 && NameKey(row.ParentName) == parent))
                    return new StudentMatch(row.Id, true, StudentDuplicateReason.SameName);
                sameName ??= new StudentMatch(row.Id, false, StudentDuplicateReason.SameName);
            }
            else if (phoneMatches)
            {
                samePhone ??= new StudentMatch(row.Id, false, StudentDuplicateReason.SamePhone);
            }
        }
        return sameName ?? samePhone;
    }

    /// <summary>A name without case, extra spaces and Vietnamese marks: "Nguyễn  Thị Đào" and "nguyen thi dao" are equal.</summary>
    public static string NameKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var key = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(c))
            {
                if (key.Length > 0 && key[^1] != ' ') key.Append(' ');
            }
            else
            {
                key.Append(c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c));
            }
        }
        return key.ToString().TrimEnd();
    }
}
