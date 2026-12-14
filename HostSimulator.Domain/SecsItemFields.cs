using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace HostSimulator.Domain
{
    /// <summary>Reads and compares fields inside a SECS-II item tree.</summary>
    public static class SecsItemFields
    {
        /// <summary>Returns the item at the path, or null when the path does not exist.</summary>
        public static SecsItemData Find(SecsItemData root, IEnumerable<int> path)
        {
            var item = root;
            foreach (var index in path)
            {
                if (item?.Children == null || index < 0 || index >= item.Children.Count)
                    return null;
                item = item.Children[index];
            }
            return item;
        }

        /// <summary>True when format and value are identical, including every child of a list.</summary>
        public static bool AreEqual(SecsItemData left, SecsItemData right)
        {
            if (left == null || right == null)
                return left == null && right == null;
            if (left.Format != right.Format)
                return false;

            if (left.Format == SecsDataFormat.List)
                return left.Children.Count == right.Children.Count
                    && left.Children.Zip(right.Children, AreEqual).All(same => same);

            if (left.Value is Array leftArray && right.Value is Array rightArray)
                return StructuralComparisons.StructuralEqualityComparer.Equals(leftArray, rightArray);

            return Equals(left.Value, right.Value);
        }

        public static bool Matches(SecsMessageData message, FieldCondition condition)
        {
            var field = Find(message.Item, condition.Path);
            return field != null && AreEqual(field, condition.Expected);
        }
    }
}
