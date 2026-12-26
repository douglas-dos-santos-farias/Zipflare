// The PATH as text: no registry here, so that it can be checked on its own.

function SameFolder(A, B: String): Boolean;
begin
  Result := CompareText(RemoveBackslashUnlessRoot(Trim(A)), RemoveBackslashUnlessRoot(Trim(B))) = 0;
end;

// The position of Folder's entry in Path and the length of that entry, without separators. Zero when absent.
function FindEntry(Path, Folder: String; var Size: Integer): Integer;
var
  Start, I: Integer;
begin
  Result := 0;
  Start := 1;
  for I := 1 to Length(Path) + 1 do
    if (I > Length(Path)) or (Path[I] = ';') then
    begin
      Size := I - Start;
      if (Size > 0) and SameFolder(Copy(Path, Start, Size), Folder) then
      begin
        Result := Start;
        Exit;
      end;
      Start := I + 1;
    end;
end;

function AddEntry(Path, Folder: String): String;
var
  Size: Integer;
begin
  Result := Path;
  if FindEntry(Path, Folder, Size) > 0 then
    Exit;
  // A trailing separator stays trailing: removing the entry then gives back the same text.
  if Path = '' then
    Result := Folder
  else if Path[Length(Path)] = ';' then
    Result := Path + Folder + ';'
  else
    Result := Path + ';' + Folder;
end;

function RemoveEntry(Path, Folder: String): String;
var
  Start, Size: Integer;
begin
  Result := Path;
  Start := FindEntry(Path, Folder, Size);
  if Start = 0 then
    Exit;
  if Start + Size <= Length(Path) then
    Delete(Result, Start, Size + 1)
  else if Start > 1 then
    Delete(Result, Start - 1, Size + 1)
  else
    Result := '';
end;
