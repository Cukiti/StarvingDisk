using StarvingDisk.Models;
namespace StarvingDisk.Services;
public interface IBaselineCatalogStore
{
    Task<BaselineCatalog> ListAsync(CancellationToken token = default);
    Task ForgetReferenceAsync(BaselineReference entry, CancellationToken token = default);
}
