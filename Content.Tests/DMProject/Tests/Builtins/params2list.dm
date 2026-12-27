/proc/RunTest()
	ASSERT(params2list("a;b;c") ~= list(a="", b="", c=""))
	ASSERT(json_encode(params2list("a;a;a")) == @#{"a":["","",""]}#)

	ASSERT(params2list("a=1;b=2") ~= list(a="1", b="2"))
	ASSERT(params2list("a=1;a=2")["a"] ~= list("1","2"))

	// A + is a space, unless it's encoded
	ASSERT(params2list("say=hi+there;b=2") ~= list(say="hi there", b="2"))
	ASSERT(params2list("a=b%2Bc") ~= list(a="b+c"))

	// Backslashes are nothing special
	ASSERT(params2list(@"a=C:\dir") ~= list(a=@"C:\dir"))
	ASSERT(params2list(@"a=x\ny") ~= list(a=@"x\ny"))
	ASSERT(params2list(@"a=\[b\]") ~= list(a=@"\[b\]"))
	ASSERT(params2list("a=end\\") ~= list(a="end\\"))
