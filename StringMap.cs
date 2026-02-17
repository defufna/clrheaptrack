namespace ClrHeapTrack
{
	internal class StringMap
	{
		private Dictionary<int, string> map = new();
		private int maxId = 1;

		public int Count => map.Count;

		public MappedString Add(string s)
		{
			var result = new MappedString { Id = maxId++, Value = s };
			map.Add(result.Id, result.Value);
			return result;
		}

		public void Inject(StreamWriter writer)
		{
			for (int i = 1; i < maxId; i++)
			{
				string mapped = map[i];
				writer.WriteLine($"s {mapped.Length:x} {mapped}");
			}
		}
	}
}

