using TutorManagement.Modules.Organizations.Api.CenterApplications;
using TutorManagement.Modules.Organizations.Api.Centers;
using TutorManagement.Modules.Organizations.Contracts.CenterApplications;
using TutorManagement.Modules.Organizations.Contracts.Centers;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Centers, change requests and approved applications share one tax code rule: 10 digits (optionally -XXX for a
/// branch) for organizations, 12 digits for an individual tutor (the citizen ID number since 01/07/2025).
/// </summary>
public sealed class TaxCodeRuleTests
{
    [Theory]
    [InlineData("0312345678", true)]
    [InlineData("0312345678-001", true)]
    [InlineData("079123456789", true)]
    [InlineData("031234567", false)]
    [InlineData("03123456789", false)]
    [InlineData("0791234567890", false)]
    [InlineData("079123456789-001", false)]
    [InlineData("03123456AB", false)]
    public void Every_center_form_accepts_the_same_tax_codes(string taxCode, bool valid)
    {
        var create = new CreateCenterRequestValidator().Validate(new CreateCenterRequest(
            "Gia sư Nguyễn Văn A", "Gia sư A", taxCode, null, "1 Lê Lợi, Huế", "a@example.com", "0912345678"));
        var change = new RequestCenterChangeRequestValidator().Validate(new RequestCenterChangeRequest(
            "Gia sư Nguyễn Văn A", "Gia sư A", taxCode, null, "1 Lê Lợi, Huế", "a@example.com", "0912345678",
            "Đổi mã số thuế", "Ảnh CCCD"));
        var approve = new ApproveCenterApplicationRequestValidator().Validate(new ApproveCenterApplicationRequest(
            "Gia sư Nguyễn Văn A", null, taxCode, null, "1 Lê Lợi, Huế", null));

        Assert.Equal(valid, create.IsValid);
        Assert.Equal(valid, change.IsValid);
        Assert.Equal(valid, approve.IsValid);
    }
}
