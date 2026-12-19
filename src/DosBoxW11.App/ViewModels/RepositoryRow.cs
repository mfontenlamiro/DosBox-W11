namespace DosBoxW11.App.ViewModels;

/// <summary>
/// One row of covers in the Repository grid. The grid is a virtualised list of rows, so only the rows on
/// screen are created, however many games the folder holds. Each row has a fixed number of slots, so a
/// row reused while scrolling keeps its cards and only shows other games in them.
/// </summary>
public sealed class RepositoryRow
{
    /// <summary>The most covers in one row (a 4K screen fits about 20).</summary>
    public const int MaxColumns = 24;

    public RepositoryRow(IReadOnlyList<RepositoryGroupViewModel> cards)
    {
        Cards = cards;
        Slots = new RepositoryGroupViewModel?[MaxColumns];
        for (var i = 0; i < cards.Count && i < MaxColumns; i++)
        {
            Slots[i] = cards[i];
        }
    }

    public IReadOnlyList<RepositoryGroupViewModel> Cards { get; }

    /// <summary>The cards by position; empty slots are null and hidden.</summary>
    public RepositoryGroupViewModel?[] Slots { get; }

    public bool SameCards(IReadOnlyList<RepositoryGroupViewModel> other)
    {
        if (other.Count != Cards.Count)
        {
            return false;
        }

        for (var i = 0; i < other.Count; i++)
        {
            if (!ReferenceEquals(other[i], Cards[i]))
            {
                return false;
            }
        }

        return true;
    }
}
