namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// کارخانه‌ی ساخت ErpClient مخصوص هر شعبه.
    /// چون هر شعبه یوزرنیم/پسورد جدا در ERP دارد، یک ErpClient سراسری کافی نیست.
    /// </summary>
    public interface IErpClientFactory
    {
        IErpClient CreateForBranch(string username, string password);
    }
}