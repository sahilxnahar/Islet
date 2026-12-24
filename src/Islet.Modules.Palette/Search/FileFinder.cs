// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>Some of what was found, or all of it.</summary>
/// <param name="Files">Best first, and each with its question, if opening it needs one.</param>
/// <param name="IsLast">False when there is more on its way.</param>
internal sealed record FileAnswer(
    IReadOnlyList<(FoundFile File, string? Question)> Files, bool IsLast, Trouble Trouble, IReadOnlyList<string> NotCovered);

/// <summary>
/// Files by name, asked for as somebody types and answered a little later.
///
/// The index is asked on a thread of its own once the typing pauses, and the next key
/// drops whatever was on its way. Everything is closed when the palette is.
/// </summary>
internal sealed class FileFinder(Func<IFileIndex> open, TimeSpan? pause = null) : IDisposable
{
    /// <summary>
    /// Shorter than the gap between two keys of somebody typing at an ordinary speed, so
    /// it saves the questions inside a burst and is not felt after one.
    /// </summary>
    private static readonly TimeSpan UsualPause = TimeSpan.FromMilliseconds(60);

    /// <summary>More than are shown, since ones the index likes are not always ones to show first.</summary>
    private const int Asked = 60;

    /// <summary>Two letters are in the middle of nearly everything.</summary>
    private const int ShortestAnywhere = 3;

    /// <summary>
    /// And for the slow question, how much longer. The index cannot be stopped part way
    /// through one, so whatever was typed next would have to wait for it.
    /// </summary>
    private static readonly TimeSpan LongerPause = TimeSpan.FromMilliseconds(120);

    private readonly TimeSpan _pause = pause ?? UsualPause;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private LatestWorker? _worker;
    private int _question;

    /// <param name="found">Called on the UI thread, once or twice, unless something else is asked first.</param>
    public void Ask(FileQuery query, int most, Action<FileAnswer> found)
    {
        var question = ++_question;

        if (_worker is null)
        {
            // Opened on the thread that will use it, the first time that it does.
            IFileIndex? index = null;
            _worker = new LatestWorker("Palette: files") { Closing = () => index?.Dispose() };
            _index = () => index ??= open();
        }

        var current = _index!;
        _worker.Do(stale =>
        {
            try
            {
                foreach (var answer in Answers(current, query, most, stale))
                {
                    if (stale()) return;
                    Say(answer);
                }
            }
            catch (Exception ex)
            {
                // Said as well as written down, or the palette would be looking for ever.
                Log.Write($"Palette: could not look for files ({ex.GetType().Name})");
                Say(new FileAnswer([], true, Trouble.NoAnswer, []));
            }
        }, _pause);

        // Behind any key already pressed, and checked again once it gets there.
        void Say(FileAnswer answer) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (question == _question) found(answer);
        });
    }

    private Func<IFileIndex>? _index;

    public void Drop()
    {
        _question++;
        _worker?.Drop();
    }

    /// <summary>Gives back the thread and the index.</summary>
    public void Dispose()
    {
        _question++;
        _worker?.Dispose();
        _worker = null;
        _index = null;
    }

    private static IEnumerable<FileAnswer> Answers(Func<IFileIndex> index, FileQuery query, int most, Func<bool> stale)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trouble = Trouble.None;
        List<(FoundFile, string?)> best = [];
        var count = 0;

        try
        {
            var found = index().Named(query, Reach.Words, Asked);

            // The index gives the newest of them. When there were more, the one with the
            // very name typed may be an old one that was left out.
            if (found.Count >= Asked && !stale()) found = [.. found, .. index().Named(query, Reach.Exactly, Asked)];
            best = Best(found);
        }
        catch (IndexException ex)
        {
            trouble = ex.Trouble;
        }

        count = best.Count;
        var deeper = trouble is Trouble.None && count < most && query.Words.Min(word => word.Length) >= ShortestAnywhere;
        if (deeper && count > 0) yield return new FileAnswer(best, false, Trouble.None, []);
        if (stale()) yield break;

        if (deeper)
        {
            for (var since = Environment.TickCount64; Environment.TickCount64 - since < LongerPause.TotalMilliseconds; Thread.Sleep(10))
            {
                if (stale()) yield break;
            }

            var before = best;
            try
            {
                best = Best(index().Named(query, Reach.Anywhere, Asked));
                count += best.Count;
            }
            catch (IndexException ex)
            {
                // What was found stands. Only the rest is missing.
                trouble = before.Count == 0 ? ex.Trouble : Trouble.None;
                best = [];
            }
        }

        if (count > 0 || trouble is not Trouble.None)
        {
            yield return new FileAnswer(best, true, trouble, []);
            yield break;
        }

        if (stale()) yield break;
        yield return new FileAnswer([], true, index().State(), index().NotCovered());

        List<(FoundFile, string?)> Best(IEnumerable<FoundFile> files)
        {
            var now = DateTime.UtcNow;
            return files
                .Where(file => known.Add(file.Path))
                .Select(file => (File: file, Score: query.Score(file, now)))
                .Where(entry => entry.Score is not null)
                .OrderByDescending(entry => entry.Score)
                .ThenByDescending(entry => entry.File.Changed)
                .Take(most)
                .Select(entry => (entry.File, Opening.Question(entry.File)))
                .ToList();
        }
    }
}
