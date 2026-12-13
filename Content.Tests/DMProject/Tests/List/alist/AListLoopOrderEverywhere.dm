// Everything that goes through an alist's keys does so in the same order as a loop

/proc/RunTest()
	var/alist/AL = alist(5 = "five", 1 = "one", -3 = "minus three")

	var/list/keys = list()
	for(var/key in AL)
		keys += key
	ASSERT(keys.Join(",") == "-3,1,5")

	var/list/pairs = list()
	for(var/key, value in AL)
		pairs += "[key]=[value]"
	ASSERT(pairs.Join(",") == "-3=minus three,1=one,5=five")

	ASSERT(AL.Join(",") == "-3,1,5")
	ASSERT(list2params(AL) == "-3=minus+three&1=one&5=five")

	// The alist made by adding two is in order
	var/alist/sum = AL + alist(2 = "two", -8 = "minus eight")
	ASSERT(sum.Join(",") == "-8,-3,1,2,5")

	// However the keys get in
	var/alist/added = alist()
	added.Add(3, 1, 2)
	ASSERT(added.Join(",") == "1,2,3")
	added = alist()
	added += list(3, 1, 2)
	ASSERT(added.Join(",") == "1,2,3")
	added = alist()
	added |= list(3, 1, 2)
	ASSERT(added.Join(",") == "1,2,3")

	// A loop goes through the keys the list had when it started
	keys = list()
	for(var/key in AL)
		keys += key
		if(key == -3)
			AL[0] = "zero"
			AL -= 5
	ASSERT(keys.Join(",") == "-3,1,5")
	ASSERT(AL.Join(",") == "-3,0,1")
