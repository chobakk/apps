using Microsoft.Data.SqlClient;

namespace ContractorApp.Core;

/// <summary>A store whose user signed in with a password of their own.</summary>
public interface IAccount
{
    Task ChangePassword(string oldPassword, string newPassword);
}

public record PasswordChange(string Old, string New);

public static class Passwords
{
    public const string Rule = "رمز عبور باید ۸ تا ۱۲۸ نویسه باشد، فقط عدد یا یک نویسه تکراری نباشد و نام کاربری در آن نباشد.";

    /// <summary>SQL Server cannot check this itself: the Windows policy would also refuse the short passwords that come from the old system.</summary>
    public static void Check(string user, string password)
    {
        if (password.Length is < 8 or > 128 || password.All(char.IsDigit) || password.Distinct().Count() < 4 || user.Length > 2 && password.Contains(user, StringComparison.OrdinalIgnoreCase))
            throw new StoreException(Rule);
    }

    /// <summary>The connection string holds the user and the old password.</summary>
    public static async Task Change(string connectionString, string newPassword)
    {
        var user = new SqlConnectionStringBuilder(connectionString);
        if (user.IntegratedSecurity) throw new StoreException("شما با حساب ویندوز وارد شده‌اید. رمز آن را در ویندوز عوض کنید.");
        Check(user.UserID, newPassword);
        try { await Task.Run(() => SqlConnection.ChangePassword(connectionString, newPassword)); }
        catch (SqlException e) when (e.Number is 18456 or 18470 or 18486) { throw new StoreException("رمز فعلی درست نیست."); }
        catch (SqlException e) { throw new StoreException("رمز عبور عوض نشد. ارتباط با پایگاه داده را بررسی کنید.", e); }
    }
}
