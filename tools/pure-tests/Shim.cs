global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
global using HtmlAgilityPack;
global using MainCore.Entities;
global using MainCore.Enums;
global using MainCore.Parsers;
global using Xunit;
global using Shouldly;
global using MainCore.Models;

namespace StronglyTypedIds
{
    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class)]
    public sealed class StronglyTypedIdAttribute : Attribute { }
}

namespace Xunit
{
    [AttributeUsage(AttributeTargets.Method)] public class FactAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class TheoryAttribute : FactAttribute { }
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public class InlineDataAttribute : Attribute
    {
        public object?[] Data { get; }
        public InlineDataAttribute(params object?[] data) { Data = data; }
    }
}

namespace Shouldly
{
    public class ShouldAssertException : Exception { public ShouldAssertException(string m) : base(m) { } }

    public static class ShouldlyShim
    {
        static string Fmt(object? o) => o is System.Collections.IEnumerable e && o is not string
            ? "[" + string.Join(", ", e.Cast<object?>().Select(Fmt)) + "]" : (o?.ToString() ?? "null");

        public static void ShouldBe<T>(this T? actual, T? expected, string? customMessage = null)
        {
            // Like real Shouldly: two collections compare by their elements, not by reference.
            if (actual is System.Collections.IEnumerable ea && expected is System.Collections.IEnumerable ee && actual is not string)
            {
                if (!ea.Cast<object?>().SequenceEqual(ee.Cast<object?>()))
                    throw new ShouldAssertException($"expected {Fmt(expected)} but was {Fmt(actual)}");
                return;
            }
            if (!EqualityComparer<T?>.Default.Equals(actual, expected))
                throw new ShouldAssertException($"expected {Fmt(expected)} but was {Fmt(actual)}");
        }
        public static void ShouldBe<T>(this IEnumerable<T>? actual, IEnumerable<T>? expected, bool ignoreOrder = false, string? customMessage = null)
        {
            var a = actual!.ToList(); var e = expected!.ToList();
            if (ignoreOrder) { a = a.OrderBy(x => x?.GetHashCode()).ToList(); e = e.OrderBy(x => x?.GetHashCode()).ToList(); }
            if (!a.SequenceEqual(e)) throw new ShouldAssertException($"expected {Fmt(e)} but was {Fmt(a)}");
        }
        // Added 2026-12-17: the plain Shouldly string assertions the newer tests use.
        public static void ShouldContain(this string? actual, string expected, string? customMessage = null)
        { if (actual is null || !actual.Contains(expected, StringComparison.Ordinal)) throw new ShouldAssertException($"expected \"{actual}\" to contain \"{expected}\""); }
        public static void ShouldNotContain(this string? actual, string expected, string? customMessage = null)
        { if (actual is not null && actual.Contains(expected, StringComparison.Ordinal)) throw new ShouldAssertException($"expected \"{actual}\" not to contain \"{expected}\""); }
        public static void ShouldStartWith(this string? actual, string expected, string? customMessage = null)
        { if (actual is null || !actual.StartsWith(expected, StringComparison.Ordinal)) throw new ShouldAssertException($"expected \"{actual}\" to start with \"{expected}\""); }
        public static void ShouldNotBe<T>(this T? actual, T? notExpected, string? customMessage = null)
        { if (EqualityComparer<T?>.Default.Equals(actual, notExpected)) throw new ShouldAssertException($"expected not {Fmt(notExpected)}"); }
        public static void ShouldBeGreaterThan<T>(this T actual, T expected) where T : IComparable<T>
        { if (actual.CompareTo(expected) <= 0) throw new ShouldAssertException($"expected {Fmt(actual)} > {Fmt(expected)}"); }
        public static void ShouldBeLessThan<T>(this T actual, T expected) where T : IComparable<T>
        { if (actual.CompareTo(expected) >= 0) throw new ShouldAssertException($"expected {Fmt(actual)} < {Fmt(expected)}"); }
        // Collection-expression arguments ([1, 2, 3]) are ambiguous between the two generic ShouldBe
        // overloads above; this non-generic one wins overload resolution (added 2026-12-17).
        public static void ShouldBe(this IEnumerable<int>? actual, int[] expected)
        { if (!actual!.SequenceEqual(expected)) throw new ShouldAssertException($"expected {Fmt(expected)} but was {Fmt(actual)}"); }
        public static void ShouldBeTrue(this bool actual) { if (!actual) throw new ShouldAssertException("expected true"); }
        public static void ShouldBeFalse(this bool actual) { if (actual) throw new ShouldAssertException("expected false"); }
        public static void ShouldBeNull<T>(this T? actual) { if (actual is not null) throw new ShouldAssertException($"expected null but was {Fmt(actual)}"); }
        public static void ShouldBeNull<T>(this T? actual) where T : struct { if (actual.HasValue) throw new ShouldAssertException($"expected null but was {actual}"); }
        public static T ShouldNotBeNull<T>([System.Diagnostics.CodeAnalysis.NotNull] this T? actual) { if (actual is null) throw new ShouldAssertException("expected not null"); return actual; }
        public static void ShouldBeEmpty<T>(this IEnumerable<T> actual) { if (actual.Any()) throw new ShouldAssertException("expected empty"); }
        public static void ShouldAllBe<T>(this IEnumerable<T> actual, System.Linq.Expressions.Expression<Func<T, bool>> f)
        { var c = f.Compile(); if (!actual.All(c)) throw new ShouldAssertException("not all match"); }
        public static void ShouldBeSameAs(this object? actual, object? expected) { if (!ReferenceEquals(actual, expected)) throw new ShouldAssertException("expected same instance"); }
        public static void ShouldBeInRange<T>(this T actual, T min, T max) where T : IComparable<T>
        {
            if (actual.CompareTo(min) < 0 || actual.CompareTo(max) > 0) throw new ShouldAssertException($"expected {Fmt(actual)} to be in range [{Fmt(min)}, {Fmt(max)}]");
        }
    }
}
