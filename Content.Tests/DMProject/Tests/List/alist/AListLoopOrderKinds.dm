// A loop over an alist visits its keys one kind of value after the other, whatever order they were added in

/datum/thing

/proc/some_proc()

/proc/check_order(list/expected, alist/AL)
	ASSERT(AL.len == expected.len)

	var/position = 0
	for(var/key in AL)
		position++
		ASSERT(key == expected[position])
	ASSERT(position == expected.len)

/proc/RunTest()
	var/obj/an_obj = new
	var/mob/a_mob = new
	var/datum/thing/a_datum = new
	var/list/a_list = list(1)
	var/alist/an_alist = alist("a" = 1)

	// One key of each kind, in the order a loop visits them
	var/list/expected = list(
		null,
		an_obj,
		a_mob,
		"text",
		/mob,
		/obj,
		/turf,
		/area,
		world,
		a_list,
		/datum/thing,
		a_datum,
		/savefile,
		/proc/some_proc,
		/list,
		7,
		/client,
		/image,
		an_alist,
		/alist
	)

	// Added from last to first
	var/alist/AL = alist()
	for(var/i = expected.len, i >= 1, i--)
		AL[expected[i]] = i
	check_order(expected, AL)

	// Added every other one, then the rest
	AL = alist()
	for(var/i = 2, i <= expected.len, i += 2)
		AL[expected[i]] = i
	for(var/i = 1, i <= expected.len, i += 2)
		AL[expected[i]] = i
	check_order(expected, AL)

	// /atom/movable is with the types of objs and /atom with the types of turfs
	expected = list(/mob, /atom/movable, /atom, /area, /datum)
	AL = alist()
	for(var/i = expected.len, i >= 1, i--)
		AL[expected[i]] = i
	check_order(expected, AL)

	// /mutable_appearance is with the types of images, after the numbers
	expected = list(/datum, 1, /mutable_appearance)
	AL = alist()
	for(var/i = expected.len, i >= 1, i--)
		AL[expected[i]] = i
	check_order(expected, AL)
