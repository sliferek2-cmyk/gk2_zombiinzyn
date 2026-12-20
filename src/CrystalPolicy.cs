using System;
using System.Globalization;
using System.Text;

namespace GK2.ZombieEngineer
{
    /// <summary>Rules for a single real weekly crystal stack; independent of Unity and testable.</summary>
    internal static class CrystalPolicy
    {
        internal const int Batch = 4;
        /// <summary>Normalize localized identities without relying on the game's UI language.</summary>
        internal static string Normalize(string s)
        {
            var b=new StringBuilder();
            foreach(char c in (s??"").Normalize(NormalizationForm.FormD).ToLowerInvariant())
                if(Char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark) b.Append(c=='ł'?'l':c);
            return b.ToString();
        }
        /// <summary>Recognize only the blue crystal, not blue research points or other gems.</summary>
        internal static bool IsCrystal(string id,string name)
        {
            string n=Normalize(name), k=Normalize(id);
            return k=="bluecrystal" || k=="crystalblue" || n=="bluecrystal" || n=="bluecrystals" ||
                n=="niebieskikrysztal" || n=="niebieskiekrysztaly" || n=="blekitnykrysztal" || n=="blekitnekrysztaly";
        }
        /// <summary>Restrict collection to the swamp area, using its runtime ID or localized name.</summary>
        internal static bool Swamp(string value)
        {
            string s=Normalize(value); return s.Contains("swamp") || s.Contains("bagien") || s.Contains("bagno") || s.Contains("bagna");
        }
        /// <summary>Require the complete existing stack to fit both the stock ceiling and destination.</summary>
        internal static bool Fits(int count,long remaining,int space)
        { return count>0 && count<=Batch && remaining>=count && space>=count; }
    }

    /// <summary>Do not scan outside the selected day; bound retries and stop after one weekly native stack.</summary>
    internal sealed class CrystalSchedule
    {
        private int day=-1, delivered;
        private double next;
        /// <summary>Reset on a new save/session.</summary>
        internal void Reset() { day=-1; delivered=0; next=0; }
        /// <summary>Allow a single scan every ten seconds of real time on the native Envy day only.</summary>
        internal bool Due(int absoluteDay,int dayNumber,int envy,double now)
        {
            if(day!=absoluteDay) { day=absoluteDay; delivered=0; next=0; }
            if(absoluteDay<0 || envy<1 || envy>6 || dayNumber!=envy || delivered>=CrystalPolicy.Batch || now<next) return false;
            next=now+10; return true;
        }
        /// <summary>Allow a configurable retry immediately when enabling the feature.</summary>
        internal void Wake() { next=0; }
        /// <summary>Count only inventory-confirmed transfers, never a forecast or failed action.</summary>
        internal void Delivered(int count) { if(count>0) delivered=Math.Min(CrystalPolicy.Batch,delivered+count); }
        /// <summary>Track only the remainder of this session's weekly stack.</summary>
        internal int Remaining { get { return CrystalPolicy.Batch-delivered; } }
    }
}
