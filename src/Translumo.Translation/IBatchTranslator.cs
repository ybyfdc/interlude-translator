using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Translumo.Translation
{
    /// <summary>Translates a batch of nonempty text lines in their original order.</summary>
    public interface IBatchTranslator
    {
        /// <summary>Returns one nonempty translation per input line, preserving the input order.</summary>
        Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> sourceLines,
            CancellationToken cancellationToken = default);
    }
}
