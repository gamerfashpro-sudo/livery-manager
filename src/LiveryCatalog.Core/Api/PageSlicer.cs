namespace LiveryCatalog.Core.Api;

/// <summary>
/// На сайте страница каталога — 11 карточек, а интерфейс просит страницу своего размера (24).
/// План говорит, какие страницы сайта запросить и сколько пропустить в начале, чтобы получить ровно нужный кусок.
/// </summary>
public static class PageSlicer
{
    public const int ServerPerPage = 11;

    public sealed record Plan(int FirstServerPage, int LastServerPage, int Skip, int Take)
    {
        public IEnumerable<int> ServerPages => Enumerable.Range(FirstServerPage, LastServerPage - FirstServerPage + 1);
    }

    /// <param name="page">страница интерфейса, с 0</param>
    public static Plan MakePlan(int page, int pageSize, int serverPerPage = ServerPerPage)
    {
        if (page < 0) page = 0;
        if (pageSize < 1) pageSize = 1;
        var start = (long)page * pageSize;
        var first = (int)(start / serverPerPage) + 1; // страницы сайта с 1
        var last = (int)((start + pageSize - 1) / serverPerPage) + 1;
        return new Plan(first, last, (int)(start % serverPerPage), pageSize);
    }

    public static T[] Cut<T>(IEnumerable<T> fetched, Plan plan) => fetched.Skip(plan.Skip).Take(plan.Take).ToArray();
}
