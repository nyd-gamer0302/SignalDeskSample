namespace SignalDesk.Domain
{
    /// <summary>차가 들어오는 방향.</summary>
    public enum Approach { North = 0, East = 1, South = 2, West = 3 }

    /// <summary>
    /// 이동류 하나 = 어느 방향에서 들어와 직진하는가 / 좌회전하는가.
    /// 저장소에는 정수 코드 하나로 싣는다: 방향 × 2 + (좌회전이면 1), 없으면 -1.
    /// </summary>
    public readonly record struct Movement(Approach From, bool Left)
    {
        public const int None = -1;
        public int Code => (int)From * 2 + (Left ? 1 : 0);
        public static Movement? FromCode(int code) => code < 0 ? null : new Movement((Approach)(code / 2), code % 2 == 1);

        /// <summary>진행 방향(도, 시계 방향, 0 = 화면 위쪽). 남쪽에서 들어온 차는 북쪽(0°)으로 간다.</summary>
        public double Heading => From switch
        {
            Approach.South => 0,
            Approach.West => 90,
            Approach.North => 180,
            _ => 270,
        };
    }

    /// <summary>A링 · B링의 지금 이동류(저장소 JSON 그대로).</summary>
    public sealed class MovementPair
    {
        public int A { get; set; } = Movement.None;
        public int B { get; set; } = Movement.None;
    }
}
