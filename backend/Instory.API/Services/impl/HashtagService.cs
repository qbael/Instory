using System.Text.RegularExpressions;
using Instory.API.Models;
using Instory.API.Repositories;
using Microsoft.EntityFrameworkCore;

public class HashtagService : IHashtagService
{
    private readonly IHashtagRepository _hashtagRepository;
    private readonly IPostHashtagRepository _postHashtagRepository;
    private readonly IHashtagTrendRepository _hashtagTrendRepository;

    public HashtagService(IHashtagRepository hashtagRepository, IHashtagTrendRepository hashtagTrendRepository, IPostHashtagRepository postHashtagRepository)
    {
        _hashtagRepository = hashtagRepository;
        _hashtagTrendRepository = hashtagTrendRepository;
        _postHashtagRepository = postHashtagRepository;
    }
    private List<string> ExtractHashtags(string caption)
    {
        if (string.IsNullOrWhiteSpace(caption)) return new List<string>();

        var matches = Regex.Matches(caption, @"#([\p{L}\p{N}_]+)");

        return matches
            .Select(m => m.Groups[1].Value.ToLower())
            .Distinct()
            .ToList();
    }
    private async Task UpsertTrendAsyncService(int hashtagId, DateTime date)
    {
        var trend = await _hashtagTrendRepository.GetHashtagTrendAsync(hashtagId, date);

        if (trend != null)
        {
            trend.PostCount++;
        }
        else
        {
            trend = new HashtagTrend
            {
                HashtagId = hashtagId,
                Date = date,
                PostCount = 1
            };
            await _hashtagTrendRepository.AddAsync(trend);
        }

    }
    private async Task DecreaseTrendAsyncService(int hashtagId, DateTime date)
    {
        var trend = await _hashtagTrendRepository.GetHashtagTrendAsync(hashtagId, date);
        if (trend != null && trend.PostCount > 0)
        {
            trend.PostCount--;
            if (trend.PostCount == 0)
            {
                _hashtagTrendRepository.Remove(trend);
            }
        }
    }
    public async Task ProcessHashtagsAsync(int postId, string caption)
    {
        var tags = ExtractHashtags(caption);

        var postHashtags = new List<PostHashtag>();

        foreach (var tag in tags)
        {
            var hashtag = await _hashtagRepository.GetByTagAsync(tag);

            if (hashtag == null)
            {
                hashtag = new Hashtag
                {
                    Tag = tag,
                    TotalPost = 0,
                    CreatedAt = DateTime.UtcNow
                };

                await _hashtagRepository.AddAsync(hashtag);
                await _hashtagRepository.SaveChangesAsync();
            }

            await _hashtagRepository.IncreasePostCountAsync(hashtag.Id);

            postHashtags.Add(new PostHashtag
            {
                PostId = postId,
                HashtagId = hashtag.Id
            });

            await UpsertTrendAsyncService(hashtag.Id, DateTime.UtcNow);
        }

        await _postHashtagRepository.AddRangeAsync(postHashtags);
    }

    public async Task<List<HashtagDTO>> GetTrendingHashtagsAsync(int top = 10)
    {
        var now = DateTime.UtcNow;
        var last1Days = now.AddDays(-1);
        var last3Days = now.AddDays(-3);
        var last7Days = now.AddDays(-7);

        var trendQuery = _hashtagTrendRepository.GetRecentTrends(last7Days);

        var grouped = trendQuery
            .GroupBy(ht => ht.HashtagId)
            .Select(g => new
            {
                HashtagId = g.Key,
                Last24h = g.Where(x => x.Date >= last1Days).Sum(x => x.PostCount),
                Last3d = g.Where(x => x.Date >= last3Days).Sum(x => x.PostCount),
                Last7d = g.Sum(x => x.PostCount)
            });

        var scored = grouped.Select(x => new
        {
            x.HashtagId,
            Score = x.Last24h * 0.5 + x.Last3d * 0.3 + x.Last7d * 0.2
        });

        var result = await scored
            .OrderByDescending(x => x.Score)
            .Take(top)
            .Join(_hashtagRepository.GetAllHashtags(),
                x => x.HashtagId,
                h => h.Id,
                (x, h) => new HashtagDTO
                {
                    Id = h.Id,
                    Tag = h.Tag,
                    TotalPost = h.TotalPost,
                    Score = x.Score
                }).ToListAsync();
        return result;
    }

    public async Task<List<HashtagDTO>> SearchHashtagsAsync(string query, int limit = 10)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new List<HashtagDTO>();
        }

        var searchTerm = query.Replace("#", "").ToLower().Trim();

        var result = await _hashtagRepository.GetAllHashtags()
            .Where(h => h.Tag != null && h.Tag.Contains(searchTerm))
            .OrderByDescending(h => h.TotalPost)
            .Take(limit)
            .Select(h => new HashtagDTO
            {
                Id = h.Id,
                Tag = h.Tag,
                TotalPost = h.TotalPost,
            })
            .ToListAsync();

        return result;
    }

    public async Task UpdateHashtagAsync(int postId, string oldCaption, string newCaption, DateTime postCreateAt)
    {
        var oldTags = ExtractHashtags(oldCaption ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var newTags = ExtractHashtags(newCaption ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var tagsToAdd = newTags.Except(oldTags, StringComparer.OrdinalIgnoreCase).ToList();
        var tagsToRemove = oldTags.Except(newTags, StringComparer.OrdinalIgnoreCase).ToList();

        var trendDate = postCreateAt.Date;
        foreach (var tag in tagsToRemove)
        {
            var hashtag = await _hashtagRepository.GetByTagAsync(tag);
            if (hashtag != null)
            {
                await _hashtagRepository.DecreasePostCountAsync(hashtag.Id);

                var postHashtag = await _postHashtagRepository.GetByPostAndHashtagAsync(postId, hashtag.Id);
                if (postHashtag != null)
                {
                    _postHashtagRepository.Remove(postHashtag);
                }

                await DecreaseTrendAsyncService(hashtag.Id, trendDate);
            }
        }

        var newPostHashtag = new List<PostHashtag>();

        foreach (var tag in tagsToAdd)
        {
            var hashtag = await _hashtagRepository.GetByTagAsync(tag);

            if (hashtag == null)
            {
                hashtag = new Hashtag
                {
                    Tag = tag,
                    TotalPost = 0,
                    CreatedAt = DateTime.UtcNow
                };

                await _hashtagRepository.AddAsync(hashtag);
                await _hashtagRepository.SaveChangesAsync();
            }
            await _hashtagRepository.IncreasePostCountAsync(hashtag.Id);

            newPostHashtag.Add(new PostHashtag
            {
                PostId = postId,
                HashtagId = hashtag.Id
            });

            await UpsertTrendAsyncService(hashtag.Id, trendDate);
        }

        if (newPostHashtag.Any())
        {
            await _postHashtagRepository.AddRangeAsync(newPostHashtag);
        }
    }
}