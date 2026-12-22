using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

internal static partial class DirNames {
    static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
    const decimal BytesPerMB=1048576m;

    sealed class MatchOptions {
        public bool IgnoreExtension;
        public decimal? MinimumMB;
        public decimal Tolerance;
        public long Limit { get { return MinimumMB.HasValue ? (long)(MinimumMB.Value*BytesPerMB) : -1; } }

        static decimal ParseNumber(string text,string field) {
            decimal value;
            Check(Regex.IsMatch(text,@"^(?:[0-9]+(?:[.,][0-9]+)?|[.,][0-9]+)$"),
                field+". Введи неотрицательное число, например 1 или 0,5.");
            Check(decimal.TryParse(text.Replace(',','.'),NumberStyles.AllowDecimalPoint,Inv,out value),
                field+". Число слишком велико.");
            return value;
        }
        public static MatchOptions Parse(bool ignore,string minimum,string delta) {
            var rule=new MatchOptions { IgnoreExtension=ignore };
            if (!String.IsNullOrEmpty(minimum)) {
                rule.MinimumMB=ParseNumber(minimum,"Минимальный размер");
                Check(rule.MinimumMB.Value<=Int64.MaxValue/BytesPerMB,"Слишком большой порог в МБ.");
            }
            if (!String.IsNullOrEmpty(delta))
                rule.Tolerance=ParseNumber(delta,"Допустимая разница");
            return rule;
        }
        public static MatchOptions Command(string[] args,out string output) {
            string min=null, delta=null;
            bool ignore=false;
            output=null;
            for(int i=3;i<args.Length;i++) {
                string key=args[i];
                if(key=="--ignore-extension" && !ignore) ignore=true;
                else if((key=="--min-mb" && min==null) || (key=="--delta-percent" && delta==null)) {
                    Check(++i<args.Length && args[i].Length>0,"После "+key+" укажи число.");
                    if(key=="--min-mb") min=args[i]; else delta=args[i];
                } else if(!key.StartsWith("--",StringComparison.Ordinal) && output==null) output=key;
                else throw new ArgumentException("Неизвестный или повторный параметр. "+key);
            }
            output=output??"pairs.csv";
            return Parse(ignore,min,delta);
        }
    }

    // The first input is the reference, even if a saved comparison is applied in reverse.
    static decimal? Difference(long reference,long current) {
        if(reference==current) return 0m;
        if(reference==0) return null;
        return Math.Abs(current-reference)*100m/reference;
    }
    static string Percent(decimal? value) {
        if(!value.HasValue) return "—";
        if(value>0 && value<0.000001m) return "<0,000001";
        return value.Value.ToString("0.######",Ru);
    }
    static string Via(Group g) {
        if(!g.Paired) return "";
        return g.Manual ? "Вручную" : (g.A[0].Bytes==g.B[0].Bytes ? "Точно" : "По допуску");
    }

    // Exact groups are already reserved. Search the remaining sizes separately per extension.
    // With a sorted list, the closest eligible opposite-side sizes are adjacent. Removing
    // a pair exposes at most one new gap. Keep ties for the user rather than picking by order.
    sealed class SizeNode {
        public Group Group;
        public long Bytes;
        public bool Left,Blocked,Removed;
        public SizeNode Prev,Next,PrevSame,NextSame;
        public int Count { get { return Left ? Group.A.Count : Group.B.Count; } }
        public void Remove() {
            Removed=true;
            if(PrevSame!=null) PrevSame.NextSame=NextSame;
            if(NextSame!=null) NextSame.PrevSame=PrevSame;
        }
    }
    sealed class Gap : IComparable<Gap> {
        public SizeNode Lo, Hi;
        public long Distance { get { return Hi.Bytes-Lo.Bytes; } }
        public int CompareTo(Gap other) {
            int cmp=Distance.CompareTo(other.Distance);
            return cmp==0 ? Lo.Bytes.CompareTo(other.Lo.Bytes) : cmp;
        }
    }
    static bool Eligible(SizeNode lo,SizeNode hi,decimal tolerance) {
        if(lo==null || hi==null || lo.Left==hi.Left) return false;
        return Difference(lo.Left ? lo.Bytes : hi.Bytes,lo.Left ? hi.Bytes : lo.Bytes)<=tolerance;
    }
    static void Link(SizeNode lo,SizeNode hi,decimal tolerance,SortedSet<Gap> gaps) {
        if(lo!=null) lo.Next=hi;
        if(hi!=null) hi.Prev=lo;
        if(Eligible(lo,hi,tolerance)) gaps.Add(new Gap{Lo=lo,Hi=hi});
    }
    static void Nearest(List<SizeNode> nodes,decimal tolerance) {
        if(nodes.Count<2) return;
        nodes.Sort((x,y)=>x.Bytes.CompareTo(y.Bytes));
        var gaps=new SortedSet<Gap>();
        SizeNode lastA=null,lastB=null;
        foreach(var n in nodes) {
            n.PrevSame=n.Left ? lastA : lastB;
            if(n.PrevSame!=null) n.PrevSame.NextSame=n;
            if(n.Left) lastA=n; else lastB=n;
        }
        for(int i=1;i<nodes.Count;i++) Link(nodes[i-1],nodes[i],tolerance,gaps);
        while(gaps.Count!=0) {
            var edge=gaps.Min;
            gaps.Remove(edge);
            var lo=edge.Lo; var hi=edge.Hi;
            if(lo.Removed || hi.Removed || lo.Next!=hi) continue;
            // A run of same-side files can hide a closer or tied alternative in the
            // combined list. Keep unresolved nodes in the two side-specific lists.
            var before=hi.PrevSame;
            var after=lo.NextSame;
            bool notMutual=(Eligible(before,lo,tolerance) && lo.Bytes-before.Bytes<=edge.Distance) ||
                           (Eligible(hi,after,tolerance) && after.Bytes-hi.Bytes<=edge.Distance);
            if(notMutual || lo.Count>1 || hi.Count>1 || lo.Blocked || hi.Blocked) {
                lo.Blocked=hi.Blocked=true;
                continue;
            }
            var a=lo.Left ? lo.Group : hi.Group;
            var b=lo.Left ? hi.Group : lo.Group;
            a.B=b.B;
            b.Absorbed=true;
            lo.Remove(); hi.Remove();
            Link(lo.Prev,hi.Next,tolerance,gaps);
        }
        // Keep tied choices in a common review group, without a Cartesian product in the CSV.
        Group pending=null;
        foreach(var n in nodes) {
            if(n.Removed || !n.Blocked) continue;
            if(n.Prev==null || !n.Prev.Blocked || !Eligible(n.Prev,n,tolerance)) {
                pending=n.Group;
                pending.Review=true;
            } else {
                pending.A.AddRange(n.Group.A);
                pending.B.AddRange(n.Group.B);
                n.Group.Absorbed=true;
            }
        }
    }
    static void MatchRemaining(List<Group> groups,MatchOptions rule) {
        var buckets=new Dictionary<string,List<SizeNode>>(CI);
        foreach(var g in groups) {
            if(g.A.Count>0 && g.B.Count>0) continue;
            bool left=g.A.Count>0;
            Item file=left ? g.A[0] : g.B[0];
            string ext=rule.IgnoreExtension ? "" : Extension(file.Name);
            List<SizeNode> nodes;
            if(!buckets.TryGetValue(ext,out nodes)) buckets.Add(ext,nodes=new List<SizeNode>());
            nodes.Add(new SizeNode{Group=g,Left=left,Bytes=file.Bytes});
        }
        foreach(var nodes in buckets.Values) Nearest(nodes,rule.Tolerance);
        groups.RemoveAll(g=>g.Absorbed);
    }
}
