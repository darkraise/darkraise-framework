using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Custom model cache key factory to support multiple bounded contexts.
/// </summary>
internal class ModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime)
    {
        var type = context is DataContext dataContext ? dataContext.BoundedContextType : context.GetType();
        return (type, designTime);
    }
}
