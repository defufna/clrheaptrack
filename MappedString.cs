namespace ClrHeapTrack
{
		internal class MappedString
		{
			public int Id { get; set; }
            public string Value { get; set; } = string.Empty;

            public static implicit operator string(MappedString ms) => ms.Value;
		}
}
