using Instory.API.Data;
using Instory.API.Models;
using Microsoft.EntityFrameworkCore;

namespace Instory.API.Repositories.impl;

public class HashtagTrendRepository : Repository<HashtagTrend>, IHashtagTrendRepository
{
    public HashtagTrendRepository(InstoryDbContext context) : base(context)
    {
    }
    public async Task<HashtagTrend?> GetHashtagTrendAsync(int hashtagId, DateTime date)
    {
        return await _dbSet.FirstOrDefaultAsync(t => t.HashtagId == hashtagId && t.Date == date);
    }
    public IQueryable<HashtagTrend> GetRecentTrends(DateTime fromDate)
    {
        return _context.HashtagTrends
            .Where(ht => ht.Date >= fromDate);
    }
}