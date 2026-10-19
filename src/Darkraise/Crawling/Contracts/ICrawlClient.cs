using Darkraise.Crawling.Models;
using Darkraise.Crawling.Policy;

namespace Darkraise.Crawling.Contracts;

public interface ICrawlClient
{
    Task<CrawlFetchResult> FetchAsync(CrawlRequest request, CrawlPolicy policy, CancellationToken cancellationToken = default);
}
