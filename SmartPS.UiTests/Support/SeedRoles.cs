using System.Text.RegularExpressions;
using SmartPS.Models.Auth;

namespace SmartPS.UiTests.Support;

/// <summary>
/// Vai trò mặc định lấy từ seed_data.sql (danh mục quyền, quyền của Operator/Manager, Admin có tất cả), không chép tay.
/// </summary>
internal static class SeedRoles
{
    private static readonly Lazy<(string[] All, string[] Operator, string[] Manager)> s_data = new(Parse);

    public static IReadOnlyList<string> AllPermissions => s_data.Value.All;
    public static IReadOnlyList<string> OperatorPermissions => s_data.Value.Operator;
    public static IReadOnlyList<string> ManagerPermissions => s_data.Value.Manager;

    public static User Admin() => TestUsers.Build("Admin", AllPermissions.ToArray());
    public static User Manager() => TestUsers.Build("Manager", ManagerPermissions.ToArray());
    public static User Operator() => TestUsers.Build("Operator", OperatorPermissions.ToArray());
    public static User NoPermissions() => TestUsers.Build("Guest");

    /// <summary>Vai trò tuỳ chỉnh (tên không phải Admin/Manager/Operator) với đúng các quyền cho trước.</summary>
    public static User Custom(params string[] permissions) => TestUsers.Build("Kiểm toán viên", permissions);

    private static (string[], string[], string[]) Parse()
    {
        var sql = File.ReadAllText(Path.Combine(RepoPaths.AppProject, "seed_data.sql"));

        var all = Regex.Matches(sql, @"\(\d+,\s*N'(?<n>[A-Za-z]+\.[A-Za-z]+)',\s*N'")
            .Select(m => m.Groups["n"].Value).ToArray();

        string[] ListFor(string role)
        {
            var idx = sql.IndexOf($"WHERE nr.[RoleName] = N'{role}'", StringComparison.Ordinal);
            var start = sql.LastIndexOf("INSERT INTO [RolePermissions]", idx, StringComparison.Ordinal);
            var block = sql[start..idx];
            var names = Regex.Matches(block, @"N'(?<n>[A-Za-z]+\.[A-Za-z]+)'").Select(m => m.Groups["n"].Value).ToList();
            var like = Regex.Match(block, @"LIKE N'(?<p>[A-Za-z]+)\.%'");
            if (like.Success)
            {
                names.AddRange(all.Where(a => a.StartsWith(like.Groups["p"].Value + ".", StringComparison.Ordinal)));
            }

            return names.Distinct().ToArray();
        }

        return (all, ListFor("Operator"), ListFor("Manager"));
    }
}
