using System.Runtime.ExceptionServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// Wavefronts (9.3.1 and 6.3.1): where the rows of CTBs are substreams, a row can be decoded while the one above it still is, as
// soon as that is two CTBs further.
internal sealed partial class HevcPictureDecoder
{
    // More decoders than one for so many CTBs of a row only wait for each other.
    private const int CtbsOfHelper = 8;

    // The decoders that share the rows out, and what they tell each other: how many CTBs of a row are done, and the contexts after
    // its second one.
    private HevcPictureDecoder[] _helpers = [];
    private int[] _progress = [];
    private byte[][] _rowContexts = [];
    private ExceptionDispatchInfo? _failure;
    private int _failedRow;
    private int _nextRow;

    // Decodes a slice segment that begins a row of CTBs and has more rows; false when it is not such a one.
    private bool TryDecodeRows(int start, bool isDependent)
    {
        int width = _sps.PicWidthInCtbs;
        int rows = _substreamStarts.Length - 1;
        bool isOneTile = _pps.TileColumns == 1 && _pps.TileRows == 1;
        if (_threads <= 1 || !_pps.EntropyCodingSyncEnabled || !isOneTile || _trace is not null)
            return false;
        if (rows < 2 || width < 2 || start % width != 0 || (start / width) + rows > _sps.PicHeightInCtbs)
            return false;

        if (!isDependent || start == 0)
            _region = ++_maps.Region;
        if (start > 0 && _ctbRegion[start - width + 1] == _region)
            _wppContexts.CopyTo(_contexts, 0);
        if (_helpers.Length == 0)
        {
            _helpers = [.. Enumerable.Range(0, _threads).Select(_ => new HevcPictureDecoder(_maps, null))];
            _rowContexts = [.. Enumerable.Range(0, _sps.PicHeightInCtbs).Select(_ => new byte[HevcContexts.InterCount])];
            _progress = new int[_sps.PicHeightInCtbs];
        }

        Array.Clear(_progress);
        (_failure, _failedRow, _nextRow) = (null, int.MaxValue, -1);
        int workers = Math.Min(Math.Min(_threads, rows), ((width - 1) / CtbsOfHelper) + 1);
        Parallel.For(
            0,
            workers,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            worker =>
            {
                HevcPictureDecoder helper = _helpers[worker];
                helper.Join(this);
                for (int row = Interlocked.Increment(ref _nextRow); row < rows; row = Interlocked.Increment(ref _nextRow))
                {
                    try
                    {
                        if (!helper.TryDecodeRow(this, start, row, rows))
                            return;
                    }
                    catch (Exception error)
                    {
                        Fail(row, ExceptionDispatchInfo.Capture(error));
                        return;
                    }
                }
            }
        );
        _failure?.Throw();
        return true;
    }

    // Keeps the failure of the uppermost row, which one decoder alone would have met.
    private void Fail(int row, ExceptionDispatchInfo failure)
    {
        lock (_progress)
        {
            if (row < _failedRow)
                (_failedRow, _failure) = (row, failure);
        }
    }

    private void Join(HevcPictureDecoder owner)
    {
        Begin();
        (_header, _references) = (owner._header, owner._references);
        BeginInter();
        (_sliceAddressRs, _sliceAddressTs, _region) = (owner._sliceAddressRs, owner._sliceAddressTs, owner._region);
        (_data, _substreamStarts) = (owner._data, owner._substreamStarts);
    }

    // Decodes one row; false when one above it failed.
    private bool TryDecodeRow(HevcPictureDecoder owner, int start, int row, int rows)
    {
        int width = _sps.PicWidthInCtbs;
        for (int x = 0; x < width; x++)
        {
            if (row > 0 && !owner.TryWaitFor(row - 1, Math.Min(x + 2, width)))
                return false;
            if (x == 0)
            {
                (row == 0 ? owner._contexts : owner._rowContexts[row - 1]).CopyTo(_contexts, 0);
                _previousQpY = _header.QpY;
                _substream = row - 1;
                NextSubstream();
            }

            int ctb = start + (row * width) + x;
            DecodeCtb(ctb, x, ctb / width);
            bool isLast = _cabac.DecodeTerminate() != 0;
            if (x == 1)
                _contexts.CopyTo(owner._rowContexts[row], 0);
            if (isLast)
            {
                _cabac.Finish();
                if (row < rows - 1)
                    throw TooFewSubstreams();
                _contexts.CopyTo(owner._segmentEndContexts, 0);
                owner._rowContexts[row].CopyTo(owner._wppContexts, 0);
                owner._previousQpY = _previousQpY;
                return true;
            }

            Volatile.Write(ref owner._progress[row], x + 1);
        }

        if (_cabac.DecodeTerminate() == 0)
            throw NoSubsetEnd();
        _cabac.Finish();
        if (row == rows - 1)
            throw TooManySubstreams();
        return true;
    }

    private bool TryWaitFor(int row, int needed)
    {
        var wait = new SpinWait();
        while (Volatile.Read(ref _progress[row]) < needed)
        {
            if (Volatile.Read(ref _failure) is not null)
                return false;
            wait.SpinOnce(sleep1Threshold: -1);
        }

        return true;
    }
}
