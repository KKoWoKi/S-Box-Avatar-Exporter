// Made from the VRC Avatar Foundation's VrcAnimator.csx: the exporter and the game play an avatar's animator with the
// same code. Change it there, not here.
using System;
using System.Collections.Generic;

namespace SboxExport
{
    /// <summary>An avatar's animator: its parameters, what it can change, its animations and its layers.</summary>
    public sealed class VrcAnimator
    {
        /// <summary>The parameters. The menu sets some of them, the animator itself others.</summary>
        public List<VrcAnimatorValue> Values { get; set; } = new();

        /// <summary>Everything the animations change.</summary>
        public List<VrcAnimatorOutput> Outputs { get; set; } = new();

        /// <summary>Animations and blend trees.</summary>
        public List<VrcAnimatorMotion> Motions { get; set; } = new();

        /// <summary>Bottom to top: where two change the same thing, the later one wins.</summary>
        public List<VrcAnimatorLayer> Layers { get; set; } = new();

        /// <summary>A layer the exporter left out, as it shows nothing, was always in a state with "Write Defaults" off.</summary>
        public bool Keeps { get; set; }
    }

    public sealed class VrcAnimatorValue
    {
        public string Name { get; set; }

        /// <summary>0 on/off, 1 whole number, 2 number, 3 trigger (on until something uses it).</summary>
        public int Kind { get; set; }

        public float Default { get; set; }
    }

    public sealed class VrcAnimatorOutput
    {
        /// <summary>
        /// 0 one of the <see cref="VrcAnimator.Values"/>, 1 something being shown (above 0) or not, 2 a morph, 3 a material (a
        /// number in <see cref="Choices"/>), 4 a bone's place, 5 its turn, 6 its size.
        /// </summary>
        public int Kind { get; set; }

        /// <summary>
        /// For a material, the mark that the model's own one has: an attribute of that name. For the others it only says what it
        /// is in Unity.
        /// </summary>
        public string Name { get; set; }

        /// <summary>Which of the values it is, or which number of a place, turn or size: 0 to 3 for x, y, z, w.</summary>
        public int Part { get; set; }

        /// <summary>What it is while no animation changes it.</summary>
        public float Default { get; set; }

        /// <summary>The materials to choose from, "" for none.</summary>
        public List<string> Choices { get; set; }
    }

    /// <summary>An animation (with <see cref="Curves"/>) or a blend tree (with <see cref="Children"/>).</summary>
    public sealed class VrcAnimatorMotion
    {
        /// <summary>Seconds. An animation without any curves has none.</summary>
        public float Length { get; set; }

        public bool Loop { get; set; }
        public List<VrcAnimatorCurve> Curves { get; set; }

        /// <summary>0 an animation. A blend tree: 1 along a line, 2 simple directional, 3 freeform directional, 4 freeform cartesian, 5 direct.</summary>
        public int Tree { get; set; }

        /// <summary>The values that steer a tree, -1 for none.</summary>
        public int X { get; set; } = -1;
        public int Y { get; set; } = -1;

        /// <summary>A direct tree whose amounts are brought down to 1 when there's more.</summary>
        public bool Shared { get; set; }

        public List<VrcAnimatorChild> Children { get; set; }
    }

    public sealed class VrcAnimatorCurve
    {
        /// <summary>What it changes, a number in <see cref="VrcAnimator.Outputs"/>.</summary>
        public int Out { get; set; }

        /// <summary>Time, value, time, value... with straight lines between them, or a single value.</summary>
        public List<float> Keys { get; set; } = new();
    }

    public sealed class VrcAnimatorChild
    {
        /// <summary>A number in <see cref="VrcAnimator.Motions"/>, -1 for nothing.</summary>
        public int Motion { get; set; } = -1;

        /// <summary>Where it is in the tree.</summary>
        public float X { get; set; }
        public float Y { get; set; }

        /// <summary>In a direct tree, the value that is its amount.</summary>
        public int By { get; set; } = -1;

        public float Speed { get; set; } = 1f;
    }

    public sealed class VrcAnimatorLayer
    {
        public string Name { get; set; }
        public float Weight { get; set; } = 1f;

        /// <summary>It's the animator's first layer. A fade to or from a state without an animation isn't one there.</summary>
        public bool First { get; set; }

        public List<VrcAnimatorState> States { get; set; } = new();

        /// <summary>The layer's state machine, then those inside it.</summary>
        public List<VrcAnimatorMachine> Machines { get; set; } = new();

        /// <summary>Steps that can be taken from any state.</summary>
        public List<VrcAnimatorStep> Any { get; set; }
    }

    public sealed class VrcAnimatorMachine
    {
        /// <summary>The state it starts in.</summary>
        public int Start { get; set; }

        /// <summary>The machine it's in, -1 for the layer's own.</summary>
        public int Parent { get; set; } = -1;

        /// <summary>Which state to go to instead, if a condition holds.</summary>
        public List<VrcAnimatorStep> Enter { get; set; }

        /// <summary>Where to go in the machine around it, once left.</summary>
        public List<VrcAnimatorStep> Leave { get; set; }
    }

    public sealed class VrcAnimatorState
    {
        public string Name { get; set; }
        public int Motion { get; set; } = -1;
        public float Speed { get; set; } = 1f;

        /// <summary>Values that change the speed, or are the time itself (0 start, 1 end): -1 for none.</summary>
        public int SpeedBy { get; set; } = -1;
        public int TimeBy { get; set; } = -1;

        /// <summary>Unity's "Write Defaults" is off: what isn't animated any more stays as it is.</summary>
        public bool Keeps { get; set; }

        /// <summary>The machine it's in.</summary>
        public int Machine { get; set; }

        public List<VrcAnimatorStep> Steps { get; set; }

        /// <summary>Values to set when it starts.</summary>
        public List<VrcAnimatorDrive> Sets { get; set; }
    }

    /// <summary>A transition.</summary>
    public sealed class VrcAnimatorStep
    {
        /// <summary>The state to go to, -1 to leave the machine, or a machine: -2 the first, -3 the second...</summary>
        public int To { get; set; }

        /// <summary>
        /// Conditions that must all hold, three numbers each: a value, a comparison (0 on, 1 off, 2 greater, 3 less,
        /// 4 equal, 5 not equal) and what to compare it with.
        /// </summary>
        public List<float> If { get; set; }

        /// <summary>How far through the state's animation it goes (1 is its end), or -1 for at any time.</summary>
        public float After { get; set; } = -1f;

        /// <summary>How long the fade takes: seconds, or with <see cref="Relative"/> in lengths of the state's animation.</summary>
        public float Time { get; set; }
        public bool Relative { get; set; }

        /// <summary>Where in its animation the next state starts, 0 to 1.</summary>
        public float From { get; set; }

        /// <summary>It may start the state it's in over again.</summary>
        public bool Self { get; set; }
    }

    /// <summary>VRChat's parameter driver: sets a value when a state starts.</summary>
    public sealed class VrcAnimatorDrive
    {
        /// <summary>0 set, 1 add, 2 random between <see cref="Amount"/> and <see cref="Most"/>, 3 copy from <see cref="From"/>.</summary>
        public int Kind { get; set; }

        public int Value { get; set; }
        public float Amount { get; set; }
        public float Most { get; set; }

        /// <summary>For a random on/off: how likely on is.</summary>
        public float Chance { get; set; } = 1f;

        public int From { get; set; } = -1;

        /// <summary>For a copy: from this range to that one (four numbers), or as it is.</summary>
        public List<float> Range { get; set; }

        /// <summary>Only on the machine of the player who wears the avatar.</summary>
        public bool Local { get; set; }
    }

    /// <summary>
    /// Makes sure an animator can be played. They come from other people's files: a wrong number in one would stop the
    /// avatar's animations, and a blend tree that contains itself would never end.
    /// </summary>
    public static class VrcAnimatorCheck
    {
        /// <summary>More than any avatar has. The keys are those of all animations together.</summary>
        const int MostValues = 4096, MostOutputs = 16384, MostMotions = 32768, MostLayers = 1024, MostStates = 65536, MostKeys = 4000000;

        /// <summary>What's wrong with it, or null.</summary>
        public static string Fault( VrcAnimator a )
        {
            if ( a.Values is null || a.Outputs is null || a.Motions is null || a.Layers is null ) return "a list is missing";
            int values = a.Values.Count, outputs = a.Outputs.Count, motions = a.Motions.Count;
            if ( values > MostValues || outputs > MostOutputs || motions > MostMotions || a.Layers.Count > MostLayers ) return "it's too large";
            foreach ( var v in a.Values ) if ( v is null || !IsNumber( v.Default ) ) return "a value";
            for ( int i = 0; i < outputs; i++ )
            {
                var o = a.Outputs[i];
                if ( o is null || !IsNumber( o.Default ) || (o.Kind == 0 && !IsIn( o.Part, values )) ) return $"output {i}";
                if ( o.Kind == 5 && (o.Part < 0 || i - o.Part < 0 || i - o.Part + 3 >= outputs) ) return $"output {i}";
            }

            int keys = 0;
            for ( int i = 0; i < motions; i++ )
            {
                var m = a.Motions[i];
                if ( m is null || !IsNumber( m.Length ) || !IsOne( m.X, values ) || !IsOne( m.Y, values ) ) return $"motion {i}";
                foreach ( var c in m.Curves ?? new List<VrcAnimatorCurve>() )
                {
                    if ( c?.Keys is null || !IsIn( c.Out, outputs ) || c.Keys.Count == 0 || (c.Keys.Count > 1 && c.Keys.Count % 2 != 0) || !AreNumbers( c.Keys ) ) return $"motion {i}";
                    if ( a.Outputs[c.Out].Kind == 5 && c.Out + 3 - a.Outputs[c.Out].Part >= outputs ) return $"motion {i}";
                    keys += c.Keys.Count;
                }
                // (What a tree is made of comes before it, so none can contain itself.)
                foreach ( var c in m.Children ?? new List<VrcAnimatorChild>() )
                    if ( c is null || c.Motion < -1 || c.Motion >= i || !IsOne( c.By, values ) || !IsNumber( c.X ) || !IsNumber( c.Y ) || !IsNumber( c.Speed ) ) return $"motion {i}";
            }
            if ( keys > MostKeys ) return "it's too large";

            int all = 0;
            foreach ( var l in a.Layers )
            {
                if ( l?.States is null || l.Machines is null || !IsNumber( l.Weight ) ) return "a layer";
                int states = l.States.Count, machines = l.Machines.Count;
                all += states;
                if ( all > MostStates ) return "it's too large";
                if ( states > 0 && machines == 0 ) return $"layer '{l.Name}'";
                for ( int i = 0; i < machines; i++ )
                {
                    var m = l.Machines[i];
                    if ( m is null || !IsIn( m.Start, states ) || m.Parent < -1 || m.Parent >= i || (i > 0 && m.Parent < 0) ) return $"layer '{l.Name}'";
                    if ( !AreSteps( m.Enter, values, states, machines ) || !AreSteps( m.Leave, values, states, machines ) ) return $"layer '{l.Name}'";
                }
                foreach ( var s in l.States )
                {
                    if ( s is null || !IsOne( s.Motion, motions ) || !IsNumber( s.Speed ) || !IsOne( s.SpeedBy, values ) || !IsOne( s.TimeBy, values ) || !IsIn( s.Machine, machines ) ) return $"layer '{l.Name}'";
                    if ( !AreSteps( s.Steps, values, states, machines ) ) return $"layer '{l.Name}'";
                    foreach ( var d in s.Sets ?? new List<VrcAnimatorDrive>() )
                        if ( d is null || !IsIn( d.Value, values ) || !IsOne( d.From, values ) || !IsNumber( d.Amount ) || !IsNumber( d.Most ) || (d.Range is not null && !AreNumbers( d.Range )) ) return $"layer '{l.Name}'";
                }
                if ( !AreSteps( l.Any, values, states, machines ) ) return $"layer '{l.Name}'";
            }
            return null;
        }

        static bool AreSteps( List<VrcAnimatorStep> steps, int values, int states, int machines )
        {
            if ( steps is null ) return true;
            foreach ( var s in steps )
            {
                if ( s is null || s.To >= states || -2 - s.To >= machines || !IsNumber( s.After ) || !IsNumber( s.Time ) || !IsNumber( s.From ) ) return false;
                if ( s.If is null ) continue;
                if ( s.If.Count % 3 != 0 || !AreNumbers( s.If ) ) return false;
                for ( int i = 0; i < s.If.Count; i += 3 ) if ( !IsIn( (int)s.If[i], values ) ) return false;
            }
            return true;
        }

        static bool IsIn( int i, int count ) => i >= 0 && i < count;

        /// <summary>One of so many, or -1 for none.</summary>
        static bool IsOne( int i, int count ) => i >= -1 && i < count;

        static bool IsNumber( float f ) => !float.IsNaN( f ) && !float.IsInfinity( f );

        static bool AreNumbers( List<float> list )
        {
            foreach ( var f in list ) if ( !IsNumber( f ) ) return false;
            return true;
        }
    }

    /// <summary>Plays a <see cref="VrcAnimator"/> as Unity would.</summary>
    public sealed class VrcAnimatorPlayer
    {
        /// <summary>A layer as it is right now.</summary>
        sealed class Now
        {
            public VrcAnimatorLayer Layer;
            public int State, Next = -1;

            /// <summary>How far through its animation each state is (1 is the end, 2 the end of the second round).</summary>
            public float Time, NextTime;

            /// <summary>How far the fade to the next state is, and how long it takes: in seconds, or in lengths of the state it leaves.</summary>
            public float Fade, FadeTime;
            public bool FadeRelative;

            /// <summary>The states' lengths in seconds, as last worked out.</summary>
            public float Length = 1f, NextLength = 1f;

            /// <summary>
            /// What this layer can change, and for each: whether it's animated now, the value, and how much of what's below
            /// is added to it.
            /// </summary>
            public int[] Touches;
            public bool[] Has;
            public float[] Value, Below;

            /// <summary>Something it depends on changed, or it's moving: look at it again.</summary>
            public bool Awake = true;

            /// <summary>It only just got to its state, so what leads on from there hasn't been looked at yet.</summary>
            public bool Fresh;
        }

        readonly VrcAnimator _data;
        readonly Now[] _layers;

        /// <summary>For each layer, where an output is in its <see cref="Now.Touches"/>, or -1.</summary>
        readonly int[][] _slots;

        /// <summary>For each value, the layers it matters to.</summary>
        readonly List<int>[] _readers;

        /// <summary>For each output, the layers that change it, bottom to top.</summary>
        readonly List<int>[] _writers;

        /// <summary>For each output that is a value, that value; -1 for the others.</summary>
        readonly int[] _isValue;

        /// <summary>What isn't animated stays as it is: one state with "Write Defaults" off is enough for that.</summary>
        bool _keeps;

        readonly bool[] _stale;
        readonly List<int> _staleList = new();
        readonly List<int> _changed = new();
        readonly List<VrcAnimatorDrive> _toSet = new();
        readonly Random _random = new();

        // For working out one state's animation: the sum, and how much of it there is.
        readonly float[] _sum, _part;
        readonly float[] _sum2, _part2;

        /// <summary>The parameters as they are now. Change them with <see cref="Set"/>.</summary>
        public float[] Values { get; private set; }

        /// <summary>What everything it changes is now, in the order of <see cref="VrcAnimator.Outputs"/>.</summary>
        public float[] Shown { get; private set; }

        /// <summary>The outputs that changed in the last <see cref="Step"/>.</summary>
        public List<int> Changed => _changed;

        /// <summary>Values that a state set by itself (an outfit that switches another one off), since this was last emptied.</summary>
        public List<int> SetByItself { get; private set; } = new();

        /// <summary>It's the wearer's own machine. Other players' machines leave out what VRChat marks as local.</summary>
        public bool Local { get; set; } = true;

        /// <summary>Nothing is moving or fading, loops aside.</summary>
        public bool Settled { get; private set; }

        public VrcAnimatorPlayer( VrcAnimator data )
        {
            _data = data;
            int outs = data.Outputs.Count;
            Values = new float[data.Values.Count];
            Shown = new float[outs];
            _stale = new bool[outs];
            _isValue = new int[outs];
            _readers = new List<int>[Values.Length];
            _writers = new List<int>[outs];
            for ( int i = 0; i < Values.Length; i++ ) { Values[i] = data.Values[i].Default; _readers[i] = new(); }
            for ( int i = 0; i < outs; i++ )
            {
                _writers[i] = new();
                _isValue[i] = data.Outputs[i].Kind == 0 ? data.Outputs[i].Part : -1;
                Shown[i] = data.Outputs[i].Default;
            }

            _layers = new Now[data.Layers.Count];
            _slots = new int[_layers.Length][];
            int most = 0;
            for ( int l = 0; l < _layers.Length; l++ )
            {
                var layer = data.Layers[l];
                var touches = new List<int>();
                var slots = new int[outs];
                for ( int i = 0; i < outs; i++ ) slots[i] = -1;
                foreach ( var state in layer.States )
                {
                    Collect( state.Motion, touches, slots, l, 0 );
                    Reads( state.SpeedBy, l );
                    Reads( state.TimeBy, l );
                    ReadsOf( state.Steps, l );
                }
                ReadsOf( layer.Any, l );
                foreach ( var machine in layer.Machines ) { ReadsOf( machine.Enter, l ); ReadsOf( machine.Leave, l ); }
                _slots[l] = slots;
                _layers[l] = new Now { Layer = layer, Touches = touches.ToArray(), Value = new float[touches.Count], Below = new float[touches.Count], Has = new bool[touches.Count] };
                foreach ( var o in touches ) _writers[o].Add( l );
                most = Math.Max( most, touches.Count );
            }
            _sum = new float[most];
            _part = new float[most];
            _sum2 = new float[most];
            _part2 = new float[most];
            Restart();
        }

        /// <summary>What a motion changes, and the values that steer it.</summary>
        void Collect( int motion, List<int> touches, int[] slots, int layer, int depth )
        {
            if ( motion < 0 || depth > 16 ) return;
            var m = _data.Motions[motion];
            if ( m.Curves is not null )
                foreach ( var c in m.Curves )
                    if ( slots[c.Out] < 0 ) { slots[c.Out] = touches.Count; touches.Add( c.Out ); }
            Reads( m.X, layer );
            Reads( m.Y, layer );
            if ( m.Children is null ) return;
            foreach ( var c in m.Children ) { Reads( c.By, layer ); Collect( c.Motion, touches, slots, layer, depth + 1 ); }
        }

        void Reads( int value, int layer )
        {
            if ( value >= 0 && !_readers[value].Contains( layer ) ) _readers[value].Add( layer );
        }

        void ReadsOf( List<VrcAnimatorStep> steps, int layer )
        {
            if ( steps is null ) return;
            foreach ( var s in steps )
                if ( s.If is not null )
                    for ( int i = 0; i + 2 < s.If.Count; i += 3 ) Reads( (int)s.If[i], layer );
        }

        /// <summary>Starts every layer over, with the values as they are.</summary>
        public void Restart()
        {
            foreach ( var now in _layers )
            {
                now.Next = -1;
                now.Fade = 0f;
                now.Awake = true;
                if ( now.Layer.States.Count == 0 ) { now.State = -1; continue; }
                // (Unity starts in the default state, whatever the entry's conditions say.)
                now.State = now.Layer.Machines[0].Start;
                Begin( now, now.State, 0f, 0f, false );
            }
            for ( int i = 0; i < Shown.Length; i++ ) Touch( i );
        }

        /// <summary>Changes a parameter. Nothing is shown differently until the next <see cref="Step"/>.</summary>
        public void Set( int value, float to )
        {
            if ( value < 0 || value >= Values.Length || Values[value] == to ) return;
            Values[value] = to;
            foreach ( var l in _readers[value] ) _layers[l].Awake = true;
        }

        /// <summary>Lets time pass until nothing changes any more (loops aside), as for an avatar that has been worn for a while.</summary>
        public void Settle( int steps = 240 )
        {
            for ( int i = 0; i < steps; i++ )
            {
                Step( i < 60 ? 1f / 30f : 0.1f );
                if ( Settled && i > 2 ) return;
            }
        }

        /// <summary>Lets time pass. True if anything shown changed: see <see cref="Changed"/>.</summary>
        public bool Step( float seconds )
        {
            _changed.Clear();
            bool settled = true;
            for ( int l = 0; l < _layers.Length; l++ )
            {
                var now = _layers[l];
                if ( now.State < 0 ) continue;
                float before = now.Time;
                now.Fresh = false;
                Advance( now, seconds );
                if ( !now.Awake ) continue;
                if ( now.Next < 0 ) TakeStep( now, before );
                if ( now.Next >= 0 ) settled = false;
                Work( now, l );
                if ( now.Awake && !Loops( now ) ) settled = false;
            }

            bool keeps = AnyKeeps();
            if ( keeps != _keeps ) { _keeps = keeps; if ( !keeps ) for ( int i = 0; i < Shown.Length; i++ ) Touch( i ); }
            int count = _staleList.Count;
            for ( int i = 0; i < count; i++ ) Combine( _staleList[i] );
            _staleList.RemoveRange( 0, count );
            if ( _staleList.Count > 0 ) settled = false;

            // What states set, and values that animations change, count from the next step on.
            for ( int i = 0; i < _toSet.Count; i++ ) Drive( _toSet[i] );
            if ( _toSet.Count > 0 ) settled = false;
            _toSet.Clear();
            for ( int i = 0; i < _changed.Count; i++ )
            {
                int value = _isValue[_changed[i]];
                if ( value < 0 ) continue;
                Set( value, Shown[_changed[i]] );
                settled = false;
            }
            Settled = settled;
            return _changed.Count > 0;
        }

        void Advance( Now now, float seconds )
        {
            if ( now.Awake )
            {
                // (Values that changed since may make a blend tree longer or shorter.)
                now.Length = Lasts( now.Layer.States[now.State] );
                if ( now.Next >= 0 ) now.NextLength = Lasts( now.Layer.States[now.Next] );
            }
            now.Time += seconds / now.Length;
            if ( now.Next < 0 ) return;
            now.NextTime += seconds / now.NextLength;
            now.Fade += (now.FadeRelative ? seconds / now.Length : seconds) / now.FadeTime;
            if ( now.Fade < 1f ) return;
            now.State = now.Next;
            now.Time = now.NextTime;
            now.Length = now.NextLength;
            now.Next = -1;
            now.Fade = 0f;
            now.Fresh = true;
        }

        /// <summary>Takes the first step whose conditions hold: those from any state come first.</summary>
        void TakeStep( Now now, float before )
        {
            // (A step on from a state it has just faded to waits for the next frame, as in Unity.)
            if ( now.Fresh ) return;
            var layer = now.Layer;
            float past = 0f;
            var step = Find( layer.Any, now, before, ref past ) ?? Find( layer.States[now.State].Steps, now, before, ref past );
            if ( step is null ) return;

            int to = Follow( layer, step, layer.States[now.State].Machine );
            if ( to < 0 ) return;
            // (A step at a point of the animation is taken right there: the rest of the frame belongs to what comes after it.)
            float ago = past > 0f ? past * now.Length : 0f, faded = step.Relative ? past : ago;
            if ( step.Time <= faded )
            {
                now.State = to;
                now.Fresh = true;
                Begin( now, to, step.From, ago, false );
                return;
            }
            now.Next = to;
            now.Fade = faded / step.Time;
            now.FadeTime = step.Time;
            now.FadeRelative = step.Relative;
            Begin( now, to, step.From, ago, true );
        }

        /// <summary>The first step that can be taken now, and how far past its point the animation is already.</summary>
        VrcAnimatorStep Find( List<VrcAnimatorStep> steps, Now now, float before, ref float past )
        {
            if ( steps is null ) return null;
            foreach ( var s in steps )
            {
                if ( !s.Self && s.To == now.State ) continue;
                float over = s.After < 0f ? 0f : Past( s.After, before, now.Time );
                if ( over < 0f || !Holds( s.If ) ) continue;
                UseTriggers( s.If );
                past = over;
                return s;
            }
            return null;
        }

        /// <summary>
        /// How far past a point of its animation a state just went, or -1. A point in the first round comes by in every
        /// round, a later one only once.
        /// </summary>
        static float Past( float point, float before, float now )
        {
            if ( point > 1f ) return before < point && now >= point ? now - point : -1f;
            float round = MathF.Floor( before ), next = MathF.Floor( now );
            bool wrapped = next > round;
            if ( before - round < point && (wrapped || now - round >= point) ) return now - round - point;
            return wrapped && now - next >= point ? now - next - point : -1f;
        }

        bool Holds( List<float> conditions )
        {
            if ( conditions is null ) return true;
            for ( int i = 0; i + 2 < conditions.Count; i += 3 )
            {
                float value = Values[(int)conditions[i]], with = conditions[i + 2];
                bool holds = (int)conditions[i + 1] switch
                {
                    0 => value != 0f,
                    1 => value == 0f,
                    2 => value > with,
                    3 => value < with,
                    4 => value == with,
                    _ => value != with,
                };
                if ( !holds ) return false;
            }
            return true;
        }

        void UseTriggers( List<float> conditions )
        {
            if ( conditions is null ) return;
            for ( int i = 0; i + 2 < conditions.Count; i += 3 )
                if ( _data.Values[(int)conditions[i]].Kind == 3 ) Set( (int)conditions[i], 0f );
        }

        /// <summary>The state a step ends up in: through a machine's entry, or out of one.</summary>
        int Follow( VrcAnimatorLayer layer, VrcAnimatorStep step, int machine )
        {
            int to = step.To;
            for ( int guard = 0; guard < 16; guard++ )
            {
                if ( to >= 0 ) return to;
                if ( to <= -2 ) return Arrive( layer, -2 - to );

                // Out of a machine: the layer's own starts over, another leads on in the one around it.
                var left = layer.Machines[machine];
                if ( left.Parent < 0 ) return Arrive( layer, machine );
                machine = left.Parent;
                var on = left.Leave is null ? null : FirstHolding( left.Leave );
                if ( on is null ) return layer.Machines[machine].Start;
                to = on.To;
            }
            return -1;
        }

        /// <summary>The state a machine starts in now.</summary>
        int Arrive( VrcAnimatorLayer layer, int machine )
        {
            for ( int guard = 0; guard < 16; guard++ )
            {
                var m = layer.Machines[machine];
                var enter = m.Enter is null ? null : FirstHolding( m.Enter );
                if ( enter is null ) return m.Start;
                if ( enter.To >= 0 ) return enter.To;
                if ( enter.To == -1 ) return m.Start;
                machine = -2 - enter.To;
            }
            return layer.Machines[0].Start;
        }

        VrcAnimatorStep FirstHolding( List<VrcAnimatorStep> steps )
        {
            foreach ( var s in steps ) if ( Holds( s.If ) ) return s;
            return null;
        }

        /// <summary>A state starts: at a point of its animation, some seconds ago.</summary>
        void Begin( Now now, int state, float from, float ago, bool next )
        {
            var s = now.Layer.States[state];
            float length = Lasts( s ), start = from + ago / length;
            if ( next ) { now.NextTime = start; now.NextLength = length; }
            else { now.Time = start; now.Length = length; }
            if ( s.Sets is null ) return;
            foreach ( var d in s.Sets ) if ( Local || !d.Local ) _toSet.Add( d );
        }

        /// <summary>How long a state's animation takes in seconds: for ever if it stands still.</summary>
        float Lasts( VrcAnimatorState s )
        {
            float speed = MathF.Abs( SpeedOf( s ) );
            return speed == 0f ? float.PositiveInfinity : LengthOf( s.Motion ) / speed;
        }

        float SpeedOf( VrcAnimatorState s ) => s.SpeedBy >= 0 ? s.Speed * Values[s.SpeedBy] : s.Speed;

        void Drive( VrcAnimatorDrive d )
        {
            if ( d.Value < 0 || d.Value >= Values.Length ) return;
            int kind = _data.Values[d.Value].Kind;
            float to = d.Amount;
            if ( d.Kind == 1 ) to = Values[d.Value] + d.Amount;
            else if ( d.Kind == 2 )
                to = kind is 0 or 3 ? (_random.NextDouble() < d.Chance ? 1f : 0f)
                    : kind == 1 ? _random.Next( (int)d.Amount, (int)d.Most + 1 )
                    : d.Amount + (float)_random.NextDouble() * (d.Most - d.Amount);
            else if ( d.Kind == 3 )
            {
                if ( d.From < 0 ) return;
                to = Values[d.From];
                if ( d.Range is { Count: 4 } r )
                {
                    float at = r[1] == r[0] ? 0f : Math.Clamp( (to - r[0]) / (r[1] - r[0]), 0f, 1f );
                    to = r[2] + at * (r[3] - r[2]);
                }
            }
            if ( kind is 0 or 3 ) to = to != 0f ? 1f : 0f;
            else if ( kind == 1 ) to = MathF.Truncate( to );
            if ( Values[d.Value] == to ) return;
            Set( d.Value, to );
            if ( !SetByItself.Contains( d.Value ) ) SetByItself.Add( d.Value );
        }

        // ---------------------------------------------------------------- animations

        /// <summary>Works out what a layer shows now.</summary>
        void Work( Now now, int layer )
        {
            var state = now.Layer.States[now.State];
            if ( state.Keeps && state.Motion < 0 && now.Next < 0 )
            {
                // Nothing to play and "Write Defaults" off: all stays as the layer's last state left it.
                now.Length = Lasts( state );
                now.Awake = now.Fresh || Waits( now.Layer.Any ) || Waits( state.Steps );
                return;
            }
            int count = now.Touches.Length;
            var slots = _slots[layer];
            Array.Clear( _sum, 0, count );
            Array.Clear( _part, 0, count );
            now.Length = Lasts( state );
            float all = Play( state, now.Time, slots, _sum, _part ), all2 = 0f;
            bool moving = Moves( state, now.Time, now.Length );

            VrcAnimatorState next = null;
            float fade = 0f;
            if ( now.Next >= 0 )
            {
                next = now.Layer.States[now.Next];
                fade = now.Fade;
                Array.Clear( _sum2, 0, count );
                Array.Clear( _part2, 0, count );
                now.NextLength = Lasts( next );
                all2 = Play( next, now.NextTime, slots, _sum2, _part2 );
                moving = true;
                if ( all2 <= 0f && (next.Keeps || now.Layer.First) ) fade = 0f;
                else if ( all <= 0f && now.Layer.First && !state.Keeps ) fade = 1f;
            }

            for ( int i = 0; i < count; i++ )
            {
                int o = now.Touches[i];
                var output = _data.Outputs[o];
                bool here = _part[i] > 0f, there = fade > 0f && _part2[i] > 0f;
                float value = 0f, below = 0f;
                if ( !here && !there ) { }
                else if ( output.Kind == 3 )
                {
                    // Materials can't be mixed: it's one or the other, or whatever is below if there's more of that.
                    bool second = there && (!here || fade > 0.5f);
                    float part = second ? _part2[i] : _part[i];
                    value = (second ? _sum2[i] : _sum[i]) / part;
                    if ( (second ? next : state).Keeps && part * 2f <= (second ? all2 : all) ) below = 1f;
                    if ( here != there && fade > 0f && (second ? SeenThrough( state, all ) : SeenThrough( next, all2 )) && (second ? fade : 1f - fade) <= 0.5f ) below = 1f;
                }
                else
                {
                    // (Turns added up to more than one would count for too much.)
                    float a = output.Kind == 5 ? MathF.Max( 1f, _part[i] ) : 1f, b = output.Kind == 5 ? MathF.Max( 1f, _part2[i] ) : 1f;
                    Mix( state, _sum[i] / a, _part[i], all, 1f - fade, output.Default, ref value, ref below );
                    if ( fade > 0f ) Mix( next, _sum2[i] / b, _part2[i], all2, fade, output.Default, ref value, ref below );
                }
                bool has = here || there;
                if ( now.Has[i] == has && now.Value[i] == value && now.Below[i] == below ) continue;
                now.Has[i] = has;
                now.Value[i] = value;
                now.Below[i] = below;
                Touch( o );
            }

            // Asleep until a value it depends on changes, unless it's moving or waiting for a point in its animation.
            now.Awake = moving || now.Fresh || Waits( now.Layer.Any ) || Waits( state.Steps );
        }

        /// <summary>
        /// Adds one state's part of a value. If the state doesn't animate it, or not all of its blend tree does, the rest is
        /// the default. With "Write Defaults" off, or without any animation, it's whatever is below.
        /// </summary>
        static void Mix( VrcAnimatorState state, float sum, float part, float all, float share, float standard, ref float value, ref float below )
        {
            if ( part <= 0f && SeenThrough( state, all ) ) below += share;
            else if ( !state.Keeps ) value += (sum + standard * MathF.Max( 0f, 1f - part )) * share;
            else
            {
                value += (sum + standard * MathF.Max( 0f, 1f - all )) * share;
                below += (all - part) * share;
            }
        }

        /// <summary>Whether what a state doesn't animate comes from below, and isn't the default.</summary>
        static bool SeenThrough( VrcAnimatorState state, float all ) => state.Keeps || all <= 0f;

        /// <summary>Whether a step only waits for its point in the animation.</summary>
        bool Waits( List<VrcAnimatorStep> steps )
        {
            if ( steps is null ) return false;
            foreach ( var s in steps ) if ( s.After >= 0f && Holds( s.If ) ) return true;
            return false;
        }

        /// <summary>Whether a layer's animation goes on for ever, so there's no point in waiting for its end.</summary>
        bool Loops( Now now ) => now.Next < 0 && !now.Fresh && !Waits( now.Layer.Any ) && !Waits( now.Layer.States[now.State].Steps ) && Endless( now.Layer.States[now.State].Motion, 0 );

        bool Endless( int motion, int depth )
        {
            if ( motion < 0 || depth > 16 ) return false;
            var m = _data.Motions[motion];
            if ( m.Children is null ) return m.Loop;
            foreach ( var c in m.Children ) if ( Endless( c.Motion, depth + 1 ) ) return true;
            return false;
        }

        /// <summary>Whether a state shows something else a moment later.</summary>
        bool Moves( VrcAnimatorState state, float time, float length )
        {
            if ( state.Motion < 0 || state.TimeBy >= 0 || SpeedOf( state ) == 0f || float.IsInfinity( length ) ) return false;
            return Moves( state.Motion, time, 0 );
        }

        bool Moves( int motion, float time, int depth )
        {
            if ( motion < 0 || depth > 16 ) return false;
            var m = _data.Motions[motion];
            if ( m.Curves is not null )
            {
                if ( !m.Loop && time >= 1f ) return false;
                foreach ( var c in m.Curves ) if ( c.Keys.Count > 2 ) return true;
            }
            if ( m.Children is not null )
                foreach ( var c in m.Children ) if ( Moves( c.Motion, time, depth + 1 ) ) return true;
            return false;
        }

        /// <summary>Adds up a state's animation at a time (played backwards, it starts at the animation's end), and says how much there is in all.</summary>
        float Play( VrcAnimatorState state, float time, int[] slots, float[] sum, float[] part )
        {
            if ( state.TimeBy >= 0 ) time = Values[state.TimeBy];
            return Add( state.Motion, 1f, time, SpeedOf( state ) < 0f, slots, sum, part, 0 );
        }

        /// <summary>How long an animation is in seconds. A tree's is the mix of what it shows.</summary>
        float LengthOf( int motion )
        {
            if ( motion < 0 ) return 1f;
            float all = 0f, length = 0f;
            AddLength( motion, 1f, 1f, ref all, ref length, 0 );
            return length <= 0f ? 1f : length / MathF.Min( 1f, all );
        }

        void AddLength( int motion, float weight, float speed, ref float all, ref float length, int depth )
        {
            if ( motion < 0 || weight <= 0f || depth > 16 ) return;
            var m = _data.Motions[motion];
            if ( m.Tree == 0 )
            {
                all += weight;
                length += weight * m.Length / MathF.Max( 1e-4f, MathF.Abs( speed ) );
                return;
            }
            if ( m.Children is null ) return;
            var weights = Weigh( m );
            for ( int i = 0; i < weights.Length; i++ ) AddLength( m.Children[i].Motion, weight * weights[i], m.Children[i].Speed, ref all, ref length, depth + 1 );
        }

        float Add( int motion, float weight, float time, bool backwards, int[] slots, float[] sum, float[] part, int depth )
        {
            if ( motion < 0 || weight <= 0f || depth > 16 ) return 0f;
            var m = _data.Motions[motion];
            if ( m.Tree != 0 )
            {
                if ( m.Children is null ) return 0f;
                var weights = Weigh( m );
                float all = 0f;
                for ( int i = 0; i < weights.Length; i++ )
                    all += Add( m.Children[i].Motion, weight * weights[i], time, backwards != m.Children[i].Speed < 0f, slots, sum, part, depth + 1 );
                return all;
            }
            if ( m.Curves is null ) return weight;

            float at = (m.Loop ? Round( time, backwards ) : backwards ? 1f - Math.Clamp( time, 0f, 1f ) : Math.Clamp( time, 0f, 1f )) * m.Length;
            for ( int i = 0; i < m.Curves.Count; i++ )
            {
                var c = m.Curves[i];
                int slot = slots[c.Out], kind = _data.Outputs[c.Out].Kind;
                float value = Sample( c.Keys, at );
                if ( kind == 3 )
                {
                    // Of a material, the one there's most of.
                    if ( weight > part[slot] ) { sum[slot] = value * weight; part[slot] = weight; }
                    continue;
                }
                if ( kind == 5 && i + 3 < m.Curves.Count )
                {
                    // The four numbers of a turn belong together. Turns mix along the shorter way, which is a matter of their sign.
                    float y = Sample( m.Curves[i + 1].Keys, at ), z = Sample( m.Curves[i + 2].Keys, at ), w = Sample( m.Curves[i + 3].Keys, at );
                    float with = value * _data.Outputs[c.Out].Default + y * _data.Outputs[c.Out + 1].Default + z * _data.Outputs[c.Out + 2].Default + w * _data.Outputs[c.Out + 3].Default;
                    float signed = with < 0f ? -weight : weight;
                    sum[slot] += value * signed;
                    sum[slot + 1] += y * signed;
                    sum[slot + 2] += z * signed;
                    sum[slot + 3] += w * signed;
                    for ( int k = 0; k < 4; k++ ) part[slot + k] += weight;
                    i += 3;
                    continue;
                }
                sum[slot] += value * weight;
                part[slot] += weight;
            }
            return weight;
        }

        /// <summary>A time in a loop, 0 to 1. Backwards, it starts at the end.</summary>
        static float Round( float time, bool backwards )
        {
            if ( time < 0f ) { time = -time; backwards = !backwards; }
            time -= MathF.Floor( time );
            return backwards ? 1f - time : time;
        }

        static float Sample( List<float> keys, float time )
        {
            int count = keys.Count;
            if ( count <= 2 ) return keys[count - 1];
            if ( time <= keys[0] ) return keys[1];
            if ( time >= keys[count - 2] ) return keys[count - 1];
            // (Two keys at one time are a jump: the later one counts.)
            int low = 0, high = count / 2 - 1;
            while ( high - low > 1 )
            {
                int middle = (low + high) / 2;
                if ( keys[middle * 2] <= time ) low = middle; else high = middle;
            }
            float from = keys[low * 2], to = keys[high * 2];
            if ( to <= from ) return keys[high * 2 + 1];
            float a = keys[low * 2 + 1], b = keys[high * 2 + 1];
            return a + (b - a) * (time - from) / (to - from);
        }

        // ---------------------------------------------------------------- blend trees

        readonly Dictionary<VrcAnimatorMotion, float[]> _weights = new();

        /// <summary>How much of each child a blend tree shows.</summary>
        float[] Weigh( VrcAnimatorMotion tree )
        {
            int count = tree.Children.Count;
            if ( !_weights.TryGetValue( tree, out var w ) ) _weights[tree] = w = new float[count];
            Array.Clear( w, 0, count );
            if ( count == 0 ) return w;
            if ( tree.Tree < 5 ) { Weigh( tree, tree.X >= 0 ? Values[tree.X] : 0f, tree.Y >= 0 ? Values[tree.Y] : 0f, w ); return w; }
            float all = 0f;
            for ( int i = 0; i < count; i++ )
            {
                int by = tree.Children[i].By;
                w[i] = by >= 0 ? MathF.Max( 0f, Values[by] ) : 0f;
                all += w[i];
            }
            if ( tree.Shared && all > 1f ) for ( int i = 0; i < count; i++ ) w[i] /= all;
            return w;
        }

        /// <summary>How much of each child a tree shows at a point (any tree but a direct one).</summary>
        public static void Weigh( VrcAnimatorMotion tree, float x, float y, float[] w )
        {
            if ( tree.Tree == 1 ) AlongLine( tree.Children, x, w );
            else if ( tree.Tree == 2 ) ByDirection( tree.Children, x, y, w );
            else Freeform( tree.Children, x, y, w, tree.Tree == 3 );
        }

        /// <summary>
        /// Each child against its neighbour on the other side of x. (Several children in one place are all shown in full
        /// there, which some avatars use to play them together.)
        /// </summary>
        static void AlongLine( List<VrcAnimatorChild> children, float x, float[] w )
        {
            int last = children.Count - 1;
            x = Math.Clamp( x, children[0].X, MathF.Max( children[0].X, children[last].X ) );
            for ( int i = 0; i <= last; i++ )
            {
                float at = children[i].X;
                int other = x >= at ? i + 1 : i - 1;
                if ( other < 0 || other > last ) { w[i] = 1f; continue; }
                float to = children[other].X;
                if ( x >= at ? to < x : to > x ) continue;
                w[i] = to == at ? 1f : (x - to) / (at - to);
            }
        }

        /// <summary>Between the two children on either side of the direction, and the one in the middle.</summary>
        static void ByDirection( List<VrcAnimatorChild> children, float x, float y, float[] w )
        {
            int middle = -1, before = -1, after = -1;
            float nearestBefore = float.MaxValue, nearestAfter = float.MaxValue;
            float angle = MathF.Atan2( y, x );
            for ( int i = 0; i < children.Count; i++ )
            {
                var c = children[i];
                if ( c.X == 0f && c.Y == 0f ) { if ( middle < 0 ) middle = i; continue; }
                float turn = MathF.Atan2( c.Y, c.X ) - angle;
                float up = turn < 0f ? turn + 2f * MathF.PI : turn, down = turn > 0f ? 2f * MathF.PI - turn : -turn;
                if ( up < nearestAfter ) { nearestAfter = up; after = i; }
                if ( down < nearestBefore ) { nearestBefore = down; before = i; }
            }
            if ( after < 0 ) { if ( middle >= 0 ) w[middle] = 1f; return; }
            float rest = 1f;
            if ( x != 0f || y != 0f )
            {
                var a = children[before];
                var b = children[after];
                float cross = a.X * b.Y - a.Y * b.X;
                float wa, wb;
                if ( before == after || MathF.Abs( cross ) < 1e-6f )
                {
                    float size = a.X * a.X + a.Y * a.Y;
                    wa = MathF.Max( 0f, (x * a.X + y * a.Y) / size );
                    wb = 0f;
                }
                else
                {
                    wa = MathF.Max( 0f, (x * b.Y - y * b.X) / cross );
                    wb = MathF.Max( 0f, (a.X * y - a.Y * x) / cross );
                }
                float all = wa + wb;
                if ( all > 1f ) { wa /= all; wb /= all; all = 1f; }
                w[before] += wa;
                w[after] += wb;
                rest = 1f - all;
            }
            if ( middle >= 0 ) { w[middle] += rest; return; }
            for ( int i = 0; i < w.Length; i++ ) w[i] += rest / w.Length;
        }

        /// <summary>Each child fades out toward every other one: the nearest of those fades counts.</summary>
        static void Freeform( List<VrcAnimatorChild> children, float x, float y, float[] w, bool directional )
        {
            float all = 0f, size = MathF.Sqrt( x * x + y * y );
            for ( int i = 0; i < children.Count; i++ )
            {
                var a = children[i];
                float sizeA = MathF.Sqrt( a.X * a.X + a.Y * a.Y ), least = 1f;
                for ( int j = 0; j < children.Count && least > 0f; j++ )
                {
                    if ( i == j ) continue;
                    var b = children[j];
                    float toBx = b.X - a.X, toBy = b.Y - a.Y, toX = x - a.X, toY = y - a.Y;
                    if ( directional )
                    {
                        float sizeB = MathF.Sqrt( b.X * b.X + b.Y * b.Y ), average = (sizeA + sizeB) * 0.5f;
                        if ( average <= 0f ) continue;
                        float turnB = 0f, turn = 0f;
                        if ( sizeA > 0f && sizeB > 0f )
                        {
                            turnB = Between( a.X, a.Y, b.X, b.Y ) * 2f;
                            turn = size > 0f ? Between( a.X, a.Y, x, y ) * 2f : turnB;
                        }
                        toBx = (sizeB - sizeA) / average;
                        toBy = turnB;
                        toX = (size - sizeA) / average;
                        toY = turn;
                    }
                    float length = toBx * toBx + toBy * toBy;
                    if ( length <= 0f ) continue;
                    least = MathF.Min( least, 1f - (toX * toBx + toY * toBy) / length );
                }
                w[i] = MathF.Max( 0f, least );
                all += w[i];
            }
            if ( all > 0f ) for ( int i = 0; i < w.Length; i++ ) w[i] /= all;
            else w[0] = 1f;
        }

        /// <summary>The angle from one direction to another, -pi to pi.</summary>
        static float Between( float ax, float ay, float bx, float by ) => MathF.Atan2( ax * by - ay * bx, ax * bx + ay * by );

        // ---------------------------------------------------------------- layers over each other

        void Touch( int output )
        {
            if ( _stale[output] ) return;
            _stale[output] = true;
            _staleList.Add( output );
        }

        /// <summary>Puts the layers that change an output on top of each other.</summary>
        void Combine( int o )
        {
            _stale[o] = false;
            var output = _data.Outputs[o];
            float value = output.Default;
            bool any = false, again = false, back = _isValue[o] >= 0;
            foreach ( var l in _writers[o] )
            {
                var now = _layers[l];
                if ( now.State < 0 || now.Layer.Weight <= 0f ) continue;
                back |= !now.Layer.States[now.State].Keeps;
                int slot = _slots[l][o];
                if ( !now.Has[slot] ) continue;
                float weight = MathF.Min( 1f, now.Layer.Weight ), below = now.Below[slot];
                if ( output.Kind == 3 ) value = below < 1f && weight > 0.5f ? now.Value[slot] : any ? value : Shown[o];
                else
                {
                    // Over nothing, a part of a value goes over what's there already: it creeps toward its value.
                    if ( !any && _keeps && (below > 0f || weight < 1f) && (_isValue[o] < 0 || now.Layer.First) ) { value = Shown[o]; again = true; }
                    value = weight * (now.Value[slot] + below * value) + (1f - weight) * value;
                }
                any = true;
            }
            // Nothing animates it any more: it goes back to its default, or with "Write Defaults" off it stays.
            if ( !any && (!back || (_keeps && _isValue[o] < 0)) ) return;
            if ( Shown[o] != value )
            {
                Shown[o] = value;
                _changed.Add( o );
                if ( again ) Touch( o );
            }
        }

        /// <summary>Whether a layer plays an animation with "Write Defaults" off, which stops everything from going back by itself.</summary>
        bool AnyKeeps()
        {
            if ( _data.Keeps ) return true;
            foreach ( var now in _layers )
            {
                if ( now.State < 0 || now.Layer.Weight <= 0f ) continue;
                if ( Keeps( now.Layer.States[now.State] ) || (now.Next >= 0 && Keeps( now.Layer.States[now.Next] )) ) return true;
            }
            return false;
        }

        static bool Keeps( VrcAnimatorState state ) => state.Keeps && state.Motion >= 0;
    }
}
