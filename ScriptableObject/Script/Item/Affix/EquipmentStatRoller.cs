using System.Reflection;
using UnityEngine;

public static class EquipmentStatRoller
{
    public static CharacterStats RollStats(CharacterStats min, CharacterStats max)
        => RollStats(min, max, 0f);

    public static CharacterStats RollStats(CharacterStats min, CharacterStats max, float qualityBias)
    {
        CharacterStats result = new CharacterStats();
        RollObjectFields(min, max, result, qualityBias);
        return result;
    }

    public static CharacterSpecialStats RollSpecialStats(CharacterSpecialStats min, CharacterSpecialStats max)
        => RollSpecialStats(min, max, 0f);

    public static CharacterSpecialStats RollSpecialStats(CharacterSpecialStats min, CharacterSpecialStats max, float qualityBias)
    {
        CharacterSpecialStats result = new CharacterSpecialStats();
        RollObjectFields(min, max, result, qualityBias);
        return result;
    }

    public static CharacterStats ScaleStats(CharacterStats source, int percent)
    {
        if (source == null)
            return new CharacterStats();

        CharacterStats result = source.Copy();
        ScaleObjectFields(result, percent);
        return result;
    }

    public static CharacterSpecialStats ScaleSpecialStats(CharacterSpecialStats source, int percent)
    {
        if (source == null)
            return new CharacterSpecialStats();

        CharacterSpecialStats result = source.Copy();
        ScaleObjectFields(result, percent);
        return result;
    }

    private static void RollObjectFields(object min, object max, object result, float qualityBias)
    {
        if (min == null || max == null || result == null)
            return;

        BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        FieldInfo[] fields = result.GetType().GetFields(flags);

        foreach (FieldInfo field in fields)
        {
            if (field.FieldType == typeof(int))
            {
                int minValue = (int)field.GetValue(min);
                int maxValue = (int)field.GetValue(max);

                int value = RollInt(minValue, maxValue);
                if (maxValue > minValue && qualityBias > 0f && Random.value < Mathf.Clamp(qualityBias, 0f, 0.85f))
                    value = Mathf.Max(value, RollInt(minValue, maxValue));
                field.SetValue(result, value);
            }
            else if (field.FieldType == typeof(float))
            {
                float minValue = (float)field.GetValue(min);
                float maxValue = (float)field.GetValue(max);

                float value = RollFloat(minValue, maxValue);
                if (maxValue > minValue && qualityBias > 0f && Random.value < Mathf.Clamp(qualityBias, 0f, 0.85f))
                    value = Mathf.Max(value, RollFloat(minValue, maxValue));
                field.SetValue(result, value);
            }
        }
    }

    internal static float GetQuality(CharacterStats actual, CharacterStats min, CharacterStats max,
        CharacterSpecialStats actualSpecial, CharacterSpecialStats minSpecial, CharacterSpecialStats maxSpecial)
    {
        float sum = 0f;
        int count = 0;
        if (!MeasureQuality(actual, min, max, ref sum, ref count) ||
            !MeasureQuality(actualSpecial, minSpecial, maxSpecial, ref sum, ref count)) return -2f;
        return count == 0 ? -1f : sum / count;
    }

    private static bool MeasureQuality(object actual, object min, object max, ref float sum, ref int count)
    {
        if (min == null || max == null) return false;
        foreach (var field in min.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.FieldType != typeof(int) && field.FieldType != typeof(float)) continue;
            float low = System.Convert.ToSingle(field.GetValue(min));
            float high = System.Convert.ToSingle(field.GetValue(max));
            if (Mathf.Approximately(low, high)) continue;
            if (actual == null || high < low) return false;
            float value = System.Convert.ToSingle(field.GetValue(actual));
            if (float.IsNaN(value) || float.IsInfinity(value) || value < low - 0.0001f || value > high + 0.0001f)
                return false;
            sum += Mathf.Clamp01((value - low) / (high - low));
            count++;
        }
        return true;
    }

    private static void ScaleObjectFields(object target, int percent)
    {
        if (target == null)
            return;

        BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        FieldInfo[] fields = target.GetType().GetFields(flags);

        foreach (FieldInfo field in fields)
        {
            if (field.FieldType == typeof(int))
            {
                int value = (int)field.GetValue(target);
                field.SetValue(target, Mathf.RoundToInt(value * percent / 100f));
            }
            else if (field.FieldType == typeof(float))
            {
                float value = (float)field.GetValue(target);
                field.SetValue(target, value * percent / 100f);
            }
        }
    }

    private static int RollInt(int min, int max)
    {
        if (min == max)
            return min;

        if (max < min)
            return min;

        return Random.Range(min, max + 1);
    }

    private static float RollFloat(float min, float max)
    {
        if (Mathf.Approximately(min, max))
            return min;

        if (max < min)
            return min;

        return Random.Range(min, max);
    }
}
