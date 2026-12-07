using System.Globalization;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Application.CenterApplications;

/// <summary>Plain-text emails of the application flow, in Vietnamese.</summary>
public static class CenterApplicationEmails
{
    public const string AppName = "Quản Lý Dạy Thêm";
    private static readonly string Nl = Environment.NewLine;

    public static string ScaleLabel(CenterApplicationScale scale) => scale switch
    {
        CenterApplicationScale.Under30 => "Dưới 30 học sinh",
        CenterApplicationScale.From30To100 => "30–100 học sinh",
        CenterApplicationScale.From100To300 => "100–300 học sinh",
        _ => "Trên 300 học sinh"
    };

    public static ApplicationEmail Confirm(CenterApplication x, string token, string? url) => new(x.Email,
        $"Xác nhận email để gửi đơn xin dùng {AppName}",
        $"Chào {x.ContactName},{Nl}{Nl}" +
        $"Chúng tôi nhận được đơn xin dùng {AppName} cho trung tâm \"{x.CenterName}\". " +
        $"Để gửi đơn tới bộ phận duyệt, hãy xác nhận email này trong 7 ngày:{Nl}{Nl}" +
        Link(url, token) +
        $"{Nl}Nếu bạn không gửi đơn này, hãy bỏ qua email. Đơn chưa xác nhận sẽ tự hết hạn.");

    public static ApplicationEmail Received(CenterApplication x, string statusToken, string? url) => new(x.Email,
        $"Đã nhận đơn xin dùng {AppName}",
        $"Chào {x.ContactName},{Nl}{Nl}" +
        $"Đơn của trung tâm \"{x.CenterName}\" đã được gửi tới bộ phận duyệt. " +
        $"Nhân viên sẽ gọi điện hoặc gửi email để hỏi thêm và kiểm tra giấy tờ của trung tâm.{Nl}{Nl}" +
        $"Xem trạng thái đơn bất cứ lúc nào tại link riêng này (đừng chia sẻ cho người khác):{Nl}{Nl}" +
        Link(url, statusToken));

    public static ApplicationEmail AlreadyOpen(CenterApplication x, string statusToken, string? url) => new(x.Email,
        $"Đơn xin dùng {AppName} của bạn đang chờ duyệt",
        $"Chào {x.ContactName},{Nl}{Nl}" +
        $"Email này đã có một đơn đang chờ duyệt cho trung tâm \"{x.CenterName}\", nên đơn vừa gửi không được tạo thêm. " +
        $"Xem trạng thái đơn tại link riêng mới dưới đây (link cũ không còn dùng được):{Nl}{Nl}" +
        Link(url, statusToken));

    /// <summary>
    /// Sent only when the owner invitation could not go out with the approval; normally the invitation email
    /// itself tells the applicant the center was approved.
    /// </summary>
    public static ApplicationEmail Approved(CenterApplication x, string centerName) => new(x.Email,
        $"Đơn xin dùng {AppName} đã được duyệt",
        $"Chào {x.ContactName},{Nl}{Nl}" +
        $"Trung tâm \"{centerName}\" đã được duyệt. Nhân viên sẽ liên hệ và gửi riêng lời mời làm chủ trung tâm, " +
        "trong đó có link để tạo tài khoản (hoặc nhận lời mời bằng tài khoản đang có).");

    public static ApplicationEmail Rejected(CenterApplication x) => new(x.Email,
        $"Đơn xin dùng {AppName} chưa được chấp nhận",
        $"Chào {x.ContactName},{Nl}{Nl}" +
        $"Rất tiếc, đơn của trung tâm \"{x.CenterName}\" chưa được chấp nhận.{Nl}{Nl}Lý do: {x.ReviewNote}{Nl}{Nl}" +
        "Bạn có thể gửi đơn mới khi đã sẵn sàng.");

    public static ApplicationEmail NewForAdmin(string adminEmail, CenterApplication x, string? reviewUrl) => new(
        adminEmail,
        $"Đơn xin dùng mới: {x.CenterName} ({x.Province})",
        $"Có đơn xin dùng mới đã xác nhận email:{Nl}{Nl}" +
        $"Trung tâm: {x.CenterName}{Nl}Tỉnh/thành: {x.Province}{Nl}Quy mô: {ScaleLabel(x.Scale)}{Nl}" +
        $"Người liên hệ: {x.ContactName}{Nl}Email: {x.Email}{Nl}Số điện thoại: {x.Phone}{Nl}" +
        (x.Note is null ? string.Empty : $"Nhu cầu: {x.Note}{Nl}") +
        $"Gửi lúc: {x.CreatedAtUtc.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)}{Nl}{Nl}" +
        (reviewUrl is null ? "Mở mục Đơn xin dùng trong trang quản trị để duyệt." : $"Duyệt đơn: {reviewUrl}"));

    private static string Link(string? url, string token) => url is null ? $"Mã: {token}{Nl}" : $"{url}{Nl}";
}
