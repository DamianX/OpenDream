// A loop over an alist visits its datum keys in the order of their refs, whatever order they were added in

/datum/thing
	var/number

/datum/thing/New(number)
	src.number = number

// The number in a ref without the type of value it starts with, so 5 for "[0x21000005]"
/proc/ref_id(datum/D)
	return text2num(copytext(ref(D), -7, -1), 16)

/proc/RunTest()
	var/list/things = list()
	for(var/i in 1 to 5)
		things += new /datum/thing(i)

	var/alist/AL = alist()
	for(var/i in list(4, 2, 5, 1, 3))
		AL[things[i]] = i

	// Nothing has been deleted, so the refs are in the order the datums were created in
	var/count = 0
	for(var/datum/thing/thing in AL)
		count++
		ASSERT(thing.number == count)
	ASSERT(count == 5)

	// A new datum may be given the ref of a deleted one. Its ref still decides where it goes.
	for(var/i in list(4, 2))
		var/datum/thing/deleted = things[i]
		AL -= deleted
		things[i] = null
		del(deleted)

	var/list/new_things = list()
	for(var/i in 6 to 9)
		new_things += new /datum/thing(i)
	for(var/i = new_things.len, i >= 1, i--)
		AL[new_things[i]] = i

	count = 0
	var/previous_id = -1
	for(var/datum/thing/thing in AL)
		count++
		ASSERT(ref_id(thing) > previous_id)
		previous_id = ref_id(thing)
	ASSERT(count == 7)
