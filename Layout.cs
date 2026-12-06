using System;
using System.Collections.Generic;
using System.Linq;

namespace NeonDeck {
static class TaskbarLayout {
 public static List<Tuple<int,int>> FreeGaps(int width,IEnumerable<Tuple<int,int>> occupied,int padding){
  var gaps=new List<Tuple<int,int>>();int left=padding,right=width-padding;
  if(right<=left)return gaps;
  var spans=occupied.Select(x=>Tuple.Create(Math.Max(left,x.Item1),Math.Min(right,x.Item2))).Where(x=>x.Item2>x.Item1).OrderBy(x=>x.Item1).ToArray();
  // No evidence of the shell layout: don't place over potentially occupied UI.
  if(spans.Length==0)return gaps;
  int cursor=left;
  foreach(var span in spans){if(span.Item1>cursor)gaps.Add(Tuple.Create(cursor,span.Item1));cursor=Math.Max(cursor,span.Item2);}
  if(cursor<right)gaps.Add(Tuple.Create(cursor,right));return gaps;
 }
 public static Tuple<int,int> SelectGap(IEnumerable<Tuple<int,int>> gaps,int minimumWidth){
  return gaps.Where(x=>x.Item2-x.Item1>=minimumWidth).OrderByDescending(x=>x.Item2-x.Item1).FirstOrDefault();
 }
}
}
