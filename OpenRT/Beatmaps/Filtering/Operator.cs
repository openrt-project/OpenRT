namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>The comparison written between a search keyword and its value, as in <c>bpm&gt;=180</c>.</summary>
    public enum Operator
    {
        /// <summary><c>=</c> or <c>:</c>.</summary>
        Equal,

        /// <summary><c>!=</c> or <c>!:</c>.</summary>
        NotEqual,

        /// <summary><c>&lt;</c>.</summary>
        Less,

        /// <summary><c>&lt;=</c> or <c>&lt;:</c>.</summary>
        LessOrEqual,

        /// <summary><c>&gt;</c>.</summary>
        Greater,

        /// <summary><c>&gt;=</c> or <c>&gt;:</c>.</summary>
        GreaterOrEqual
    }
}
