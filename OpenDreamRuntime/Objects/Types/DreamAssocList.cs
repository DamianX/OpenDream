using System.Linq;
using JetBrains.Annotations;
using OpenDreamRuntime.Procs;

namespace OpenDreamRuntime.Objects.Types;

/// <summary>
/// Associative-only alternative to DreamList. Any time a key is added without an explicit value, DreamValue.Null will be implied.
/// <br/>
/// A loop over the list visits its keys in BYOND's order rather than the order they were added in, see <see cref="GetSortKey"/>.
/// </summary>
// TODO: An arglist given to New() can be used to initialize an alist with values
public sealed class DreamAssocList(DreamObjectDefinition aListDef, int size) : DreamObject(aListDef), IDreamList {
    public bool IsAssociative => true;

    private readonly Dictionary<DreamValue, DreamValue> _pairs = new(size);

    /// <summary>
    /// The keys in the order a loop visits them.<br/>
    /// Null until something first asks for the order, so a list that only ever has keys looked up in it doesn't pay for this.
    /// Once it exists, adding and removing keys keeps it up to date.
    /// </summary>
    private SortedSet<SortKey>? _order;

    /// <summary>
    /// When each key was added, for the keys that need it to find their place in the order:
    /// the kinds of key BYOND sorts by an ID OpenDream doesn't have, and a key whose ref another key of the list also has.
    /// </summary>
    private Dictionary<DreamValue, long>? _insertionNumbers;

    private long _lastInsertionNumber;

    /// <summary>
    /// Copies another list, order included
    /// </summary>
    private DreamAssocList(DreamAssocList source) : this(source.ObjectDefinition, 0) {
        _pairs = new(source._pairs);
        foreach (var pair in _pairs) {
            pair.Key.IncRef();
            pair.Value.IncRef();
        }

        _lastInsertionNumber = source._lastInsertionNumber;
        if (source._insertionNumbers != null)
            _insertionNumbers = new(source._insertionNumbers);
        if (source._order != null)
            _order = new(source._order); // Copies the tree as it is, no sorting
    }

    protected override void HandleDeletion() {
        foreach (var pair in _pairs) {
            pair.Key.DecRef();
            pair.Value.DecRef();
        }

        base.HandleDeletion();
    }

    public void Set(DreamValue key, DreamValue value, bool allowGrowth = false) {
        if (_pairs.TryGetValue(key, out var oldValue)) {
            oldValue.DecRef();
            _pairs[key] = value;
        } else {
            key.IncRef();
            _pairs[key] = value;
            KeyAdded(key);
        }

        value.IncRef();
    }

    [MustDisposeResource]
    public DreamValue GetElement(DreamValue key) {
        if (!_pairs.TryGetValue(key, out var value))
            return DreamValue.Null;

        value.IncRef();
        return value;
    }

    public bool ElementHasAssociation(DreamValue key) {
        return _pairs.ContainsKey(key);
    }

    public bool ContainsKey(DreamValue value) {
        return _pairs.ContainsKey(value);
    }

    public IEnumerable<DreamValue> Enumerate() {
        foreach (var sortKey in GetOrder()) // The keys, counter-intuitively
            yield return sortKey.Key;
    }

    public int GetLength() {
        return _pairs.Count;
    }

    public void Cut(int start = 1, int end = 0) {
        if (start != 1 && start != 0) {
            throw new DMException($"Cut() was called with non-default start value of {start}.");
        }

        if (end != 0) {
            throw new DMException($"Cut() was called with non-default end value of {end}.");
        }

        foreach (var pair in _pairs) {
            pair.Key.DecRef();
            pair.Value.DecRef();
        }

        _pairs.Clear();
        _order = null;
        _insertionNumbers = null;
        _lastInsertionNumber = 0;
    }

    public List<DreamValue> GetKeys() {
        var keys = new List<DreamValue>(_pairs.Count);

        foreach (var sortKey in GetOrder())
            keys.Add(sortKey.Key);
        return keys;
    }

    /// <remarks>The dictionary is in no particular order. <see cref="EnumeratePairs"/> is.</remarks>
    public Dictionary<DreamValue, DreamValue> GetPairs() {
        return _pairs;
    }

    public void Remove(DreamValue value) {
        if (_pairs.Remove(value, out var associatedValue)) {
            KeyRemoved(value);
            value.DecRef();
            associatedValue.DecRef();
        }
    }

    public IEnumerable<KeyValuePair<DreamValue, DreamValue>> EnumeratePairs() {
        foreach (var sortKey in GetOrder())
            yield return new(sortKey.Key, GetValueOrNull(sortKey.Key));
    }

    public DreamValue[] ToArray() {
        var order = GetOrder();
        var array = new DreamValue[order.Count];

        int i = 0;
        foreach (var sortKey in order)
            array[i++] = sortKey.Key;
        return array;
    }

    /// <summary>
    /// Copies the keys and their values into two arrays, in loop order
    /// </summary>
    /// <param name="keys">Receives the keys. Has to hold at least <see cref="GetLength"/> values.</param>
    /// <param name="values">Receives each key's value, at the key's index. Has to hold at least <see cref="GetLength"/> values.</param>
    /// <returns>How many pairs were copied</returns>
    public int CopyTo(DreamValue[] keys, DreamValue[] values) {
        int count = 0;
        int capacity = Math.Min(keys.Length, values.Length);

        foreach (var sortKey in GetOrder()) {
            if (count == capacity)
                break;

            keys[count] = sortKey.Key;
            values[count] = GetValueOrNull(sortKey.Key);
            count++;
        }

        return count;
    }

    public Dictionary<DreamValue, DreamValue> CopyPairs() {
        return new(_pairs);
    }

    public void Add(DreamValue value) {
        if (ElementHasAssociation(value)) {
            return; // calling Add("c") on alist("c" = 5) does not change anything
        }

        _pairs[value] = DreamValue.Null;
        value.IncRef();
        KeyAdded(value);
    }

    public IDreamList CreateCopy(int start = 1, int end = 0) {
        if (start != 1 || end != 0) {
            throw new DMException("list index out of bounds");
        }

        return new DreamAssocList(this);
    }

    #region Loop order

    // BYOND's type tags: the first byte of a value's ref(). DreamRefManager gives each kind of object the same tag BYOND does.
    // @formatter:off
    private const byte TagNull         = 0x00;
    private const byte TagTurf         = 0x01;
    private const byte TagString       = 0x06;
    private const byte TagMobType      = 0x08;
    private const byte TagObjType      = 0x09;
    private const byte TagTurfType     = 0x0A;
    private const byte TagAreaType     = 0x0B;
    private const byte TagResource     = 0x0C;
    private const byte TagWorld        = 0x0E;
    private const byte TagDatumType    = 0x20;
    private const byte TagSavefileType = 0x24;
    private const byte TagProc         = 0x26;
    private const byte TagListType     = 0x28;
    private const byte TagNumber       = 0x2A;
    private const byte TagAppearance   = 0x3A;
    private const byte TagClientType   = 0x3B;
    private const byte TagImageType    = 0x3F;
    private const byte TagNewerType    = 0x59;
    // @formatter:on

    /// <summary>
    /// A key along with what decides its place in the loop order: its tag, then its ID, then when it was added
    /// </summary>
    private readonly struct SortKey(DreamValue key, byte tag, ulong id, long insertionNumber) : IComparable<SortKey> {
        public const int IdBits = 56;

        public readonly DreamValue Key = key;
        public readonly long InsertionNumber = insertionNumber;

        /// <summary>The tag in the highest byte and the ID in the rest, to compare both at once</summary>
        private readonly ulong _tagAndId = ((ulong)tag << IdBits) | (id & ((1UL << IdBits) - 1));

        public int CompareTo(SortKey other) {
            if (_tagAndId != other._tagAndId)
                return _tagAndId < other._tagAndId ? -1 : 1;

            return InsertionNumber.CompareTo(other.InsertionNumber);
        }
    }

    /// <summary>
    /// Works out where a key goes in the loop order.<br/>
    /// BYOND keeps an alist sorted by its keys' refs: by the type tag, which is the ref's first byte, then by the ID that is the rest of it.
    /// So null comes first, then turfs, objs, mobs, areas, strings, type paths of atoms, lists, type paths of datums, datums, procs and numbers,
    /// with the less common kinds of value in between and after. Numbers sort by their value.
    /// <br/>
    /// What an ID is depends on the kind of value, and OpenDream can't match all of them:
    /// <list type="bullet">
    /// <item>A turf's is its position, counting along x, then y, then z. This matches.</item>
    /// <item>
    /// Any other object's is the ID in its ref(), which both BYOND and OpenDream hand out in the order objects are created,
    /// so this matches until a ref is reused after its object is deleted. The two don't reuse them alike.
    /// </item>
    /// <item>
    /// A string's, type path's, proc's, resource's or appearance's is its index in one of BYOND's internal tables, which OpenDream has no counterpart for.
    /// These stay in the order they were added to the list.
    /// </item>
    /// </list>
    /// </summary>
    /// <param name="key">The key</param>
    /// <param name="insertionNumber">When the key was added, or 0 if it doesn't need that to find its place, see <see cref="_insertionNumbers"/></param>
    private SortKey GetSortKey(DreamValue key, long insertionNumber) {
        switch (key.Type) {
            case DreamValue.DreamValueType.Float:
                return new(key, TagNumber, GetNumberId(key.UnsafeGetValueAsFloat()), insertionNumber);
            case DreamValue.DreamValueType.DreamObject:
                // A deleted object has to keep the place it had before, or it could never be found in the order again
                var dreamObject = key.GetObjectEvenIfDeleted();
                if (dreamObject == null)
                    return new(key, TagNull, 0, insertionNumber);
                if (dreamObject is DreamObjectTurf turf)
                    return new(key, TagTurf, ((ulong)turf.Z << 42) | ((ulong)turf.Y << 21) | (uint)turf.X, insertionNumber);

                // The world shares the datums' tag in OpenDream, so it gets BYOND's here
                byte tag = dreamObject is DreamObjectWorld ? TagWorld : (byte)(dreamObject.RefId >> 24);
                return new(key, tag, dreamObject.RefId & DreamRefManager.RefIdMask, insertionNumber);
            case DreamValue.DreamValueType.String:
                return new(key, TagString, 0, insertionNumber);
            case DreamValue.DreamValueType.DreamType:
                return new(key, GetTypeTag(key.MustGetValueAsType()), 0, insertionNumber);
            case DreamValue.DreamValueType.DreamResource: // BYOND gives file() another tag than 'file', OpenDream can't tell them apart
                return new(key, TagResource, 0, insertionNumber);
            case DreamValue.DreamValueType.DreamProc:
                return new(key, TagProc, 0, insertionNumber);
            case DreamValue.DreamValueType.Appearance:
                return new(key, TagAppearance, 0, insertionNumber);
            default:
                return new(key, byte.MaxValue, 0, insertionNumber);
        }
    }

    /// <summary>
    /// Whether <see cref="GetSortKey"/> gives this key an ID that places it among the keys with its tag. If not, it needs an insertion number.
    /// </summary>
    private static bool SortsById(DreamValue key) {
        return key.Type is DreamValue.DreamValueType.Float or DreamValue.DreamValueType.DreamObject;
    }

    /// <summary>
    /// Turns a number into an ID that sorts the way the numbers themselves do
    /// </summary>
    private static uint GetNumberId(float number) {
        if (float.IsNaN(number)) // Doesn't matter where, BYOND's alist breaks down when given one
            return 0;
        if (number == 0) // -0 is the same key as 0
            return 1U << 31;

        // Positive floats sort like their bits do, above all negative ones. Negative floats sort the other way around.
        uint bits = BitConverter.SingleToUInt32Bits(number);
        return (bits >> 31) == 0 ? bits | (1U << 31) : ~bits;
    }

    /// <summary>
    /// BYOND doesn't have one tag for type paths, it depends on what the type is
    /// </summary>
    private byte GetTypeTag(TreeEntry type) {
        if (type.IsSubtypeOf(ObjectTree.Atom)) {
            if (type.IsSubtypeOf(ObjectTree.Mob))
                return TagMobType;
            if (type.IsSubtypeOf(ObjectTree.Movable)) // /atom/movable is with the objs
                return TagObjType;
            if (type.IsSubtypeOf(ObjectTree.Area))
                return TagAreaType;

            return TagTurfType; // /atom is with the turfs
        }

        if (type.IsSubtypeOf(ObjectTree.Image)) // /mutable_appearance too
            return TagImageType;
        if (type == ObjectTree.List)
            return TagListType;
        if (type == ObjectTree.Client)
            return TagClientType;
        if (type.IsSubtypeOf(ObjectTree.Savefile))
            return TagSavefileType;
        if (type == ObjectTree.AssocList || type == ObjectTree.Vector || type == ObjectTree.Callee)
            return TagNewerType;

        return TagDatumType;
    }

    /// <summary>
    /// The keys in loop order, sorting them if this is the first time they're needed
    /// </summary>
    private SortedSet<SortKey> GetOrder() {
        if (_order != null)
            return _order;

        var sortKeys = new SortKey[_pairs.Count];
        int i = 0;
        foreach (var key in _pairs.Keys) {
            long insertionNumber = 0;
            _insertionNumbers?.TryGetValue(key, out insertionNumber);

            sortKeys[i++] = GetSortKey(key, insertionNumber);
        }

        _order = new(sortKeys);
        if (_order.Count != sortKeys.Length) { // Left some out because they sort the same, add the keys one by one to tell those apart
            _order.Clear();
            foreach (var sortKey in sortKeys)
                AddToOrder(_order, sortKey);
        }

        return _order;
    }

    private void AddToOrder(SortedSet<SortKey> order, SortKey sortKey) {
        if (order.Add(sortKey))
            return;

        // Another key has this tag and ID. That would be an object that was deleted while it was a key, whose ref this key's object has been given.
        // The list still holds both, so tell them apart by when they were added.
        order.Add(GetSortKey(sortKey.Key, AssignInsertionNumber(sortKey.Key)));
    }

    private long AssignInsertionNumber(DreamValue key) {
        _insertionNumbers ??= new();
        _insertionNumbers[key] = ++_lastInsertionNumber;

        return _lastInsertionNumber;
    }

    /// <summary>
    /// To be called when a key has been added to <see cref="_pairs"/>
    /// </summary>
    private void KeyAdded(DreamValue key) {
        long insertionNumber = SortsById(key) ? 0 : AssignInsertionNumber(key);

        if (_order != null)
            AddToOrder(_order, GetSortKey(key, insertionNumber));
    }

    /// <summary>
    /// To be called when a key has been removed from <see cref="_pairs"/>
    /// </summary>
    private void KeyRemoved(DreamValue key) {
        long insertionNumber = 0;
        _insertionNumbers?.Remove(key, out insertionNumber);

        _order?.Remove(GetSortKey(key, insertionNumber));
    }

    private DreamValue GetValueOrNull(DreamValue key) {
        return _pairs.TryGetValue(key, out var value) ? value : DreamValue.Null;
    }

    #endregion Loop order

    public int FindIndex(DreamValue value, int start = 1, int end = 0) {
        // Unlike list.Find(), alist.Find() doesn't pay attention to start and end
        // It returns a boolean 0/1 instead of the position of the found object
        return ElementHasAssociation(value) ? 1 : 0;
    }

    protected override bool TryGetVar(string varName, out DreamValue value) {
        if (varName == "len") {
            value = new(GetLength());
            return true;
        }

        return base.TryGetVar(varName, out value);
    }

    protected override void SetVar(string varName, DreamValue value) {
        if (varName == "len") {
            // Non-nums become 0 which is parity w/ BYOND
            if (value.TryGetValueAsInteger(out var newLen) && newLen != 0) {
                throw new DMException("length of strict associative list can only be set to 0");
            }

            // alists specifically will always either runtime or get set to 0 and cut
            Cut();
        } else {
            base.SetVar(varName, value);
        }
    }

    public void Insert(int index, DreamValue value) {
        throw new DMException("insert not allowed for this list");
    }

    public void Swap(int index1, int index2) {
        throw new DMException("swap not allowed for this list");
    }

    #region Operators

    public override DreamValue OperatorIndex(DreamValue index, DMProcState state) {
        return GetElement(index);
    }

    public override DreamValue OperatorAdd(DreamValue b, DMProcState state) {
        var listCopy = (DreamAssocList)CreateCopy();

        if (b.TryGetValueAsIDreamList(out var bList)) {
            foreach (var pair in bList.EnumeratePairs()) {
                if (listCopy.ElementHasAssociation(pair.Key)) {
                    continue;
                }

                listCopy.Set(pair.Key, pair.Value);
            }
        } else {
            listCopy.Add(b);
        }

        return new DreamValue(listCopy);
    }

    public override DreamValue OperatorSubtract(DreamValue b, DMProcState state) {
        DreamAssocList listCopy;

        if (b.TryGetValueAsIDreamList(out var bList)) {
            if (bList == this) {
                return new DreamValue(ObjectTree.CreateAssocList());
            }

            listCopy = (DreamAssocList)CreateCopy();
            foreach (DreamValue value in bList.Enumerate()) {
                listCopy.Remove(value);
            }
        } else {
            listCopy = (DreamAssocList)CreateCopy();
            listCopy.Remove(b);
        }

        return new DreamValue(listCopy);
    }

    public override DreamValue OperatorOr(DreamValue b, DMProcState state) {
        return OperatorAdd(b, state);
    }

    public override DreamValue OperatorCombine(DreamValue b, DMProcState state) {
        return OperatorAppend(b);
    }

    public override DreamValue OperatorAppend(DreamValue b) {
        if (b.TryGetValueAsIDreamList(out var bList)) {
            foreach (var pair in bList.EnumeratePairs()) {
                if (ElementHasAssociation(pair.Key)) {
                    continue;
                }

                Set(pair.Key, pair.Value);
            }
        } else {
            Add(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorRemove(DreamValue b) {
        if (b.TryGetValueAsIDreamList(out var bList)) {
            if (bList == this) {
                Cut();
            } else {
                foreach (var value in bList.Enumerate()) {
                    Remove(value);
                }
            }
        } else {
            Remove(b);
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorMask(DreamValue b, DMProcState state) {
        if (b.TryGetValueAsIDreamList(out var bList)) {
            if (bList != this) {
                foreach (var value in _pairs.Keys.ToArray()) { // In no particular order, which is fine here
                    if (!bList.ContainsKey(value)) {
                        Remove(value);
                    }
                }
            }
        } else {
            if (!ElementHasAssociation(b)) {
                Cut();
            } else {
                using var item = GetElement(b);
                Cut();
                Set(b, item);
            }
        }

        IncRef();
        return new DreamValue(this);
    }

    public override DreamValue OperatorEquivalent(DreamValue b) {
        if (!b.TryGetValueAsIDreamList(out var secondList)) {
            return DreamValue.False;
        }

        if (secondList == this) {
            return DreamValue.True;
        }

        if (GetLength() != secondList.GetLength()) {
            return DreamValue.False;
        }

        foreach (var pair in secondList.EnumeratePairs()) {
            if (!ElementHasAssociation(pair.Key)) {
                return DreamValue.False;
            }

            using var temp = GetElement(pair.Key);
            if (!temp.Equals(pair.Value)) {
                return DreamValue.False;
            }
        }

        return DreamValue.True;
    }

    #endregion Operators
}
