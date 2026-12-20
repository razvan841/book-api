using System.Collections.Concurrent;
using System.Numerics.Tensors;
using BookApi.Books;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;
using SessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;

namespace BookApi.Recommendations;

// Turns a book into a list of numbers that describes what it is about. Similar books get similar numbers.
public sealed class BookEncoder(HybridCache cache) : IDisposable
{
    // What the model was made for. The rest of a longer text is ignored, so the title comes first.
    private const int MaxWordPieces = 256;

    // The title and description count for the other 60% of the similarity between two books.
    private const float GenreShare = 0.4f;

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "book-encoder");

    private readonly BertTokenizer _tokenizer = BertTokenizer.Create(
        Path.Combine(Folder, "vocab.txt"), new BertOptions { RemoveNonSpacingMarks = true });

    // One thread per book, because several books are encoded at the same time.
    private readonly InferenceSession _model = new(
        Path.Combine(Folder, "model.onnx"), new SessionOptions { IntraOpNumThreads = 1 });

    public async Task<IReadOnlyDictionary<int, float[]>> EncodeAsync(IEnumerable<Book> books, CancellationToken cancellation)
    {
        var encoded = new ConcurrentDictionary<int, float[]>();
        await Parallel.ForEachAsync(books, cancellation, async (book, token) =>
        {
            var text = await cache.GetOrCreateAsync(
                $"text:{book.Id}", _ => ValueTask.FromResult(Encode($"{book.Title}. {book.Description}")), cancellationToken: token);
            var genres = Genres.All.Select(genre => book.Genres.Contains(genre.Name) ? 1f : 0f).ToArray();
            encoded[book.Id] = [.. Scale(text, 1 - GenreShare), .. Scale(genres, GenreShare)];
        });
        return encoded;
    }

    public void Dispose() => _model.Dispose();

    // The square root, because a similarity multiplies the numbers of two books. The part then counts for exactly its share.
    private static IEnumerable<float> Scale(float[] numbers, float share)
    {
        var length = TensorPrimitives.Norm(numbers);
        return length == 0 ? numbers : numbers.Select(number => number / length * MathF.Sqrt(share));
    }

    private float[] Encode(string text)
    {
        long[] wordPieces = [.. _tokenizer.EncodeToIds(text, MaxWordPieces, out _, out _)];
        int[] shape = [1, wordPieces.Length];
        using var output = _model.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(wordPieces, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, wordPieces.Length).ToArray(), shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(shape))
        ]);

        // The model returns numbers for every word piece. Their average describes the whole text.
        var numbers = output[0].AsTensor<float>();
        return [.. Enumerable.Range(0, numbers.Dimensions[2])
            .Select(index => Enumerable.Range(0, wordPieces.Length).Average(wordPiece => numbers[0, wordPiece, index]))];
    }
}
