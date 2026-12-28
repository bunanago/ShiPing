using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        static void StorageTests()
        {
            string origin=Path.Combine(home,"library-1"),future=Path.Combine(home,"第二个资料库");
            var prefs=Preferences.Load(origin);
            var store=new HistoryStore(origin);
            var outbox=new Outbox(origin,store);
            Check(prefs.DataRoot==origin && store.Pictures==Path.Combine(origin,"截图") && store.Movies==Path.Combine(origin,"录屏"),
                "screenshots and recordings share a single root");
            Check(StorageLocation.Normalize(@"D:\")==@"D:\拾屏","drive root resolves to dedicated folder");
            Throws(()=>StorageLocation.Normalize(@"relative\path"),"relative or ambiguous drive path rejected");
            Throws(()=>StorageLocation.Validate(store,Path.Combine(store.Root,"nested")),"cannot put new library inside old history");
            foreach(string bad in new[]{@"..\other","nul","Aux.png",@"\.","x/y","a:b","CON.txt","COM1","a?","tail.",new string('z',73)})
                Throws(()=>PictureNames.Normalize(bad),"invalid image title "+bad.Substring(0,Math.Min(bad.Length,14)));
            Check(PictureNames.Normalize("  会议 第一次.png ")=="会议 第一次","strip pasted PNG extension and surrounding whitespace");
            var instant=new DateTime(2026,8,3,9,23,42,180,DateTimeKind.Utc);
            Shot one,two;
            using(var picture=Solid(300,200))
            {
                one=store.Create(picture,instant);two=store.Create(picture,instant.AddTicks(2));
                Check(one.Picture!=two.Picture && File.Exists(one.Picture) && File.Exists(two.Picture),"same millisecond names never collide");
                string old=one.Picture;
                var scene=store.Load(one);
                store.Rename(one,scene,"周末出行.png",picture);
                Check(one.Title=="周末出行" && !File.Exists(old) && File.Exists(one.Picture),"rename on disk and in history");
                string title=one.Title;
                Throws(()=>store.Rename(one,scene,"..\\escape",picture),"reject escaping rename");
                Check(one.Title==title && File.Exists(one.Picture),"rejected title keeps old file");
                var other=store.Load(two);
                store.Rename(two,other,title,picture);
                Check(two.FileLabel=="周末出行 (2)" && File.Exists(one.Picture),"duplicate manual name gets a suffix");
                store.Rename(two,other,"",picture);
                Check(two.FileLabel==PictureNames.Generated(two.When) && File.Exists(two.Picture),"blank input regenerates a timestamp");
                string changed=two.Picture;
                File.WriteAllText(changed,"external content");
                store.Rename(two,other,"",picture);
                Check(File.ReadAllText(changed)=="external content" && two.Picture!=changed,"keep an externally modified PNG");
                var batch=outbox.Prepare(new[]{new Choice(one,false)});
                Check(Path.GetFileName(batch[0]).Contains("周末出行"),"share uses custom name");
                Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(batch[0]),DateTime.UtcNow.AddDays(-2));
                outbox.Purge(false);Check(!File.Exists(batch[0]),"expire sharing cache for renamed screenshots");
                var redaction=Samples.Mark(Tool.Cover,0,0,72,56,3,"#000000");
                scene=scene.Next(redaction);
                store.OutputFiles.Background=true;
                for(int i=0;i<6;i++)
                {
                    var state=i%2==0?scene.Jump(-1):scene;
                    using(var b=Painter.Flatten(picture,state))store.Save(one,state,b);
                }
                store.OutputFiles.Flush();
                using(var b=Pixels.Load(one.Picture))Check(b.GetPixel(17,17).R==0,"background output ends on latest edited version");
                Check(store.Load(one).Label=="周末出行" && store.Load(one).CanUndo,"rename persists independently from undo steps");
            }
            var movie="拾屏_20260803_193236_441.mp4";
            File.WriteAllBytes(Path.Combine(store.Movies,movie),new byte[]{21,31,41,51});
            File.WriteAllText(Path.Combine(store.Movies,"personal.txt"),"not ours");
            File.WriteAllText(Path.Combine(one.Folder,"extra.txt"),"do not copy");
            StorageLocation.Validate(store,future);
            var cancelled=new CancellationToken(true);
            Throws(()=>StorageLocation.CopyLibrary(store,future,cancelled,null),"cancel before copying keeps source");
            StorageLocation.CopyLibrary(store,future,CancellationToken.None,null);
            Check(File.Exists(one.Picture) && File.Exists(Path.Combine(future,"截图",one.FileLabel+".png")),"relocation keeps original and new copies");
            Throws(()=>StorageLocation.CopyLibrary(store,future,CancellationToken.None,null),"refuse to overwrite destination records");
            prefs.SaveFolder=future;prefs.Save();
            store.SwitchTo(Preferences.Load(origin).DataRoot);
            var moved=store.Entries().Single(p=>p.Id==one.Id);
            Check(moved.Title==one.Title && store.Load(moved).CanUndo && PictureOutput.Owned(moved,moved.Picture),
                "moved library reopens with name, history and managed output");
            Check(File.Exists(Path.Combine(store.Movies,movie)) && !File.Exists(Path.Combine(store.Movies,"personal.txt")) &&
                !File.Exists(Path.Combine(moved.Folder,"extra.txt")),"copy only known library files and recordings");
            var next=outbox.Prepare(new[]{new Choice(moved,false)});
            Check(next[0].StartsWith(Path.Combine(future,"Outbox")),"new shares use updated storage location");
            using(var b=Pixels.Load(next[0]))Check(b.GetPixel(17,17).R==0,"redaction present after changing drives");
            TrashStorageTests();
        }
        static void TrashStorageTests()
        {
            string origin=Path.Combine(home,"trash-origin"),migrated=Path.Combine(home,"trash-migrated");
            var store=new HistoryStore(origin);
            Check(store.Trash==Path.Combine(origin,"Trash"),"trash folder lives under managed storage root");
            Check(store.TrashCount()==0 && store.TrashEntries().Count==0,"new store starts with empty trash");
            Check(store.ClearTrash()==0,"clearing empty trash is a safe no-op");
            string missingValidId="20260803_092342_1800000_"+new string('a',32);
            Check(!store.PermanentDeleteFromTrash(missingValidId),"permanent delete of absent valid id returns false");
            Throws(()=>store.PermanentDeleteFromTrash(@"..\History"),"permanent delete rejects path traversal id");
            Throws(()=>store.RestoreFromTrash(@"..\History"),"restore rejects path traversal id");
            Throws(()=>store.RestoreFromTrash(missingValidId),"restore rejects missing trashed id");
            Throws(()=>StorageLocation.Validate(store,Path.Combine(store.Trash,"nested")),"cannot put new library inside trash");

            var instant=new DateTime(2026,8,3,9,23,42,180,DateTimeKind.Utc);
            Shot shotA,shotB,shotC,brokenShot,lockedShot;
            using(var bmp=Solid(300,200))
            {
                shotA=store.Create(bmp,instant);
                shotB=store.Create(bmp,instant.AddSeconds(10));
                shotC=store.Create(bmp,instant.AddSeconds(20));
                brokenShot=store.Create(bmp,instant.AddSeconds(30));
                lockedShot=store.Create(bmp,instant.AddSeconds(40));

                var sceneA=store.Load(shotA);
                store.Rename(shotA,sceneA,"会议纪要",bmp);
                sceneA=sceneA.Next(Samples.Mark(Tool.Cover,0,0,72,56,3,"#000000"));
                sceneA=sceneA.Next(Samples.Mark(Tool.Box,100,20,160,80,4,"#FF0000"));
                var steppedA=sceneA.Jump(-1);
                store.OutputFiles.Background=true;
                using(var view=Painter.Flatten(bmp,steppedA)) store.Save(shotA,steppedA,view);
            }
            File.Delete(brokenShot.Journal);
            brokenShot=store.Entries().Single(x=>x.Id==brokenShot.Id);
            Check(brokenShot.Broken,"broken shot fixture prepared");

            // Access thumbnail before moving to trash to confirm zero disk handle lock.
            Check(shotA.Thumb!=null,"active thumbnail loads cleanly before soft-delete");
            string shotAOriginalFolder=shotA.Folder,shotAOriginalPic=shotA.Picture;
            var t1=new DateTime(2026,8,4,10,0,0,DateTimeKind.Utc);
            var trashedA=store.MoveToTrash(shotA,t1);
            Check(!Directory.Exists(shotAOriginalFolder) && !File.Exists(shotAOriginalPic),
                "soft-delete moves history folder and managed PNG out of active locations");
            Check(!store.Entries().Any(x=>x.Id==shotA.Id),"active Entries excludes soft-deleted shot");
            Check(trashedA.Id==shotA.Id && trashedA.Title=="会议纪要" && trashedA.FileLabel=="会议纪要" &&
                trashedA.Edited && !trashedA.Broken && trashedA.HasPicture && trashedA.OriginalPictureName=="会议纪要" &&
                trashedA.DeletedUtc==t1 && File.Exists(trashedA.TrashedPicture) && File.Exists(trashedA.MetaFile) &&
                trashedA.Thumb!=null,"trashed shot exposes metadata, edited flag, files, and unlocked thumbnail");

            // Soft-delete shotB (newer), shotC (with externally modified PNG), and brokenShot (oldest deleted).
            var t2=t1.AddMinutes(5);
            var trashedB=store.MoveToTrash(shotB,t2);
            File.WriteAllText(shotC.Picture,"external user edit");
            var t3=t1.AddMinutes(10);
            var trashedC=store.MoveToTrash(shotC,t3);
            Check(!trashedC.HasPicture && File.Exists(shotC.Picture) && File.ReadAllText(shotC.Picture)=="external user edit",
                "soft-delete preserves externally modified PNG untouched");
            var t0=t1.AddMinutes(-5);
            var trashedBroken=store.MoveToTrash(brokenShot,t0);
            Check(trashedBroken.Broken && trashedBroken.DateLabel=="记录不可用" && !trashedBroken.HasPicture,
                "broken shot soft-deletes cleanly into trash");

            // Reload persistence in a fresh HistoryStore instance.
            var reloaded=new HistoryStore(origin);
            Check(reloaded.Entries().Select(x=>x.Id).SequenceEqual(new[]{lockedShot.Id}),
                "fresh HistoryStore loads only active shots, never trashed ones");
            var loadedTrash=reloaded.TrashEntries();
            Check(reloaded.TrashCount()==4 && loadedTrash.Count==4,"trash count and entries survive reload");
            Check(loadedTrash[0].Id==shotC.Id && loadedTrash[1].Id==shotB.Id && loadedTrash[2].Id==shotA.Id && loadedTrash[3].Id==brokenShot.Id,
                "trash entries sort newest-deleted first across reload");
            Check(loadedTrash[2].Title=="会议纪要" && loadedTrash[2].Edited && loadedTrash[2].DeletedUtc==t1 && loadedTrash[2].Thumb!=null,
                "reloaded trashed shot retains title, edit flag, deletion timestamp, and thumbnail");

            // Rollback on failed directory move preserves active shot and managed PNG.
            reloaded.MoveDirectory=(src,dst)=>{throw new IOException("simulated lock");};
            Throws(()=>reloaded.MoveToTrash(lockedShot),"failed move throws on soft-delete");
            reloaded.MoveDirectory=null;
            Check(Directory.Exists(lockedShot.Folder) && File.Exists(lockedShot.Picture) &&
                PictureOutput.Owned(lockedShot,lockedShot.Picture) &&
                !File.Exists(Path.Combine(lockedShot.Folder,HistoryStore.TrashMetaFile)) &&
                !File.Exists(Path.Combine(lockedShot.Folder,HistoryStore.TrashPictureFile)) &&
                reloaded.TrashCount()==4,"failed soft-delete rolls back PNG and staging metadata cleanly");

            // Lossless restore without collision.
            var restoredA=reloaded.RestoreFromTrash(shotA.Id);
            Check(!Directory.Exists(trashedA.Folder) && Directory.Exists(restoredA.Folder) && File.Exists(restoredA.Picture),
                "restore moves folder back to History and PNG back to 截图");
            Check(!File.Exists(Path.Combine(restoredA.Folder,HistoryStore.TrashMetaFile)) &&
                !File.Exists(Path.Combine(restoredA.Folder,HistoryStore.TrashPictureFile)),
                "restore removes trash metadata and staged picture from active folder");
            Check(restoredA.Title=="会议纪要" && restoredA.FileLabel=="会议纪要" && restoredA.Edited &&
                PictureOutput.Owned(restoredA,restoredA.Picture),"restored shot preserves title, edited flag, and PNG ownership");
            var restoredSceneA=reloaded.Load(restoredA);
            Check(restoredSceneA.CanUndo && restoredSceneA.CanRedo,"restore preserves full undo and redo history");
            using(var pic=Pixels.Load(restoredA.Picture))
                Check(pic.GetPixel(17,17).R==0,"restored managed PNG preserves flushed edits");

            // Delete again + restore with filename collision -> graceful suffixing.
            var trashedA2=reloaded.MoveToTrash(restoredA,t3.AddMinutes(1));
            Check(trashedA2.Id==restoredA.Id && File.Exists(trashedA2.TrashedPicture) && !File.Exists(restoredA.Picture),
                "re-deleting restored shot moves it back into trash cleanly");
            string occupiedPath=Path.Combine(reloaded.Pictures,"会议纪要.png");
            File.WriteAllText(occupiedPath,"occupied by another file");
            var collidedA=reloaded.RestoreFromTrash(restoredA.Id);
            Check(File.ReadAllText(occupiedPath)=="occupied by another file",
                "restore collision preserves existing file in 截图");
            Check(collidedA.FileLabel=="会议纪要 (2)" && collidedA.Title=="会议纪要 (2)" &&
                File.Exists(collidedA.Picture) && PictureOutput.Owned(collidedA,collidedA.Picture),
                "restore collision suffixes filename and updates managed ownership");
            var reloadedCollided=new HistoryStore(origin).Entries().Single(x=>x.Id==shotA.Id);
            Check(reloadedCollided.FileLabel=="会议纪要 (2)" && reloaded.Load(reloadedCollided).CanRedo,
                "collided restore name and edit history persist across reload");

            // Restore externally-modified-PNG shot and broken shot.
            var restoredC=reloaded.RestoreFromTrash(shotC.Id);
            Check(File.ReadAllText(restoredC.Picture)=="external user edit",
                "restoring shot without trashed PNG keeps external file untouched");
            var restoredBroken=reloaded.RestoreFromTrash(brokenShot.Id);
            Check(restoredBroken.Broken && Directory.Exists(restoredBroken.Folder) &&
                !File.Exists(Path.Combine(restoredBroken.Folder,HistoryStore.TrashMetaFile)),
                "restoring broken shot returns it cleanly to active history");

            // Location migration includes trashed items and ignores stray files inside trash folders.
            var trashedA3=reloaded.MoveToTrash(reloadedCollided,t3.AddMinutes(2));
            File.WriteAllText(Path.Combine(trashedB.Folder,"stray.txt"),"do not copy");
            StorageLocation.Validate(reloaded,migrated);
            StorageLocation.CopyLibrary(reloaded,migrated,CancellationToken.None,null);
            Check(Directory.Exists(trashedA3.Folder) && Directory.Exists(trashedB.Folder),
                "migration retains original trashed copies");
            var migratedStore=new HistoryStore(migrated);
            var migratedTrash=migratedStore.TrashEntries();
            Check(migratedStore.TrashCount()==2 && migratedTrash.Count==2 &&
                migratedTrash[0].Id==shotA.Id && migratedTrash[1].Id==shotB.Id,
                "migrated library preserves trashed items and deletion order");
            Check(!File.Exists(Path.Combine(migratedTrash[1].Folder,"stray.txt")),
                "migration copies only known managed files from trash");
            var restoredInMigrated=migratedStore.RestoreFromTrash(shotA.Id);
            Check(restoredInMigrated.Picture.StartsWith(migratedStore.Pictures,StringComparison.OrdinalIgnoreCase) &&
                File.Exists(restoredInMigrated.Picture) && PictureOutput.Owned(restoredInMigrated,restoredInMigrated.Picture) &&
                migratedStore.Load(restoredInMigrated).CanRedo,
                "trashed shot restored after migration lands in new Pictures folder with edits intact");

            // Permanent single delete handles read-only files and nested subdirectories directly on disk.
            var remainingTrashedB=migratedStore.TrashEntries().Single(x=>x.Id==shotB.Id);
            Check(remainingTrashedB.Thumb!=null,"trashed thumbnail accessed right before permanent delete");
            foreach(var file in new[]{remainingTrashedB.Original,remainingTrashedB.Journal,remainingTrashedB.TrashedPicture,remainingTrashedB.MetaFile})
                File.SetAttributes(file,FileAttributes.ReadOnly);
            string nestedReadOnlyDir=Path.Combine(remainingTrashedB.Folder,"nested");
            Directory.CreateDirectory(nestedReadOnlyDir);
            string nestedReadOnlyFile=Path.Combine(nestedReadOnlyDir,"stubborn.dat");
            File.WriteAllText(nestedReadOnlyFile,"locked");
            File.SetAttributes(nestedReadOnlyFile,FileAttributes.ReadOnly);
            File.SetAttributes(nestedReadOnlyDir,FileAttributes.ReadOnly);
            Check(migratedStore.PermanentDeleteFromTrash(shotB.Id),
                "permanent single delete succeeds even with read-only files and subfolders");
            Check(!Directory.Exists(remainingTrashedB.Folder) && !File.Exists(remainingTrashedB.Original) &&
                !File.Exists(remainingTrashedB.TrashedPicture) && migratedStore.TrashCount()==0,
                "permanent single delete wipes all trashed files completely from disk");
            Check(!migratedStore.PermanentDeleteFromTrash(shotB.Id),
                "repeating permanent delete on already-removed id is a safe no-op");

            // ClearTrash permanently deletes all trashed items while sparing unrelated folders.
            var activeInMigrated=migratedStore.Entries().Where(x=>!x.Broken).Take(2).ToList();
            Check(activeInMigrated.Count==2,"two active shots available for clear-trash test");
            var clear1=migratedStore.MoveToTrash(activeInMigrated[0]);
            var clear2=migratedStore.MoveToTrash(activeInMigrated[1]);
            File.SetAttributes(clear1.Original,FileAttributes.ReadOnly);
            string unrelatedDir=Path.Combine(migratedStore.Trash,"keep-unrelated");
            Directory.CreateDirectory(unrelatedDir);
            string unrelatedFile=Path.Combine(unrelatedDir,"note.txt");
            File.WriteAllText(unrelatedFile,"keep");
            Check(migratedStore.ClearTrash()==2,"clear trash removes both trashed items");
            Check(!Directory.Exists(clear1.Folder) && !Directory.Exists(clear2.Folder) &&
                migratedStore.TrashCount()==0 && migratedStore.TrashEntries().Count==0,
                "clear trash permanently removes all trashed shot folders from disk");
            Check(File.Exists(unrelatedFile),"clear trash leaves unrelated directories untouched");
            Check(migratedStore.ClearTrash()==0,"second clear trash returns zero");
        }
        static void RecordingTests()
        {
            string path=Path.Combine(home,"record-preferences");
            var prefs=Preferences.Load(path);
            Check(prefs.RecordKey.Text=="Shift + W" && prefs.CaptureKey.Text=="Shift + Q","independent global shortcut defaults");
            Check(prefs.RecordSound && prefs.FrameRate==30,"system audio and 30 fps enabled by default");
            prefs.RecordKey=new Shortcut(3,'R');prefs.CaptureKey=Shortcut.Off;prefs.FrameRate=60;prefs.RecordSound=false;prefs.Save();
            var again=Preferences.Load(path);
            Check(again.RecordKey.Text=="Ctrl + Alt + R" && again.CaptureKey.Key==0 && !again.RecordSound && again.FrameRate==60,
                "custom recording shortcut, sound and frame rate persisted");
            Check(ScreenRecorder.MovieSize(2560,1440)==new Size(1920,1080),"downscale large display to 1080p");
            Check(ScreenRecorder.MovieSize(1440,2560)==new Size(1080,1920),"portrait screen preserves orientation");
            Check(ScreenRecorder.MovieSize(1680,1050)==new Size(1680,1050),"no unnecessary upscaling");
            var landscape=ScreenRecorder.MovieSize(3440,1440);
            Check(landscape.Width==1920 && landscape.Height%2==0 && Math.Abs(landscape.Width*1440.0/3440-landscape.Height)<1.1,
                "ultrawide output retains aspect ratio and even dimensions");
            Check(RecordBar.Time(TimeSpan.FromSeconds(68))=="01:08" && RecordBar.Time(TimeSpan.FromSeconds(3610))=="01:00:10",
                "elapsed time across hour boundary");
            Check(AudioTimeline.Frames(TimeSpan.TicksPerHour)==172800000,"audio time scale at one hour");
            var q=new AudioTimeline();
            q.Add(4,Enumerable.Range(1,24).Select(n=>(byte)n).ToArray());
            var a=q.Read(0,7);var b2=q.Read(7,5);
            Check(a.Length==28 && a[15]==0 && a[16]==1 && a[27]==12 && b2[0]==13 && b2[11]==24 && b2[12]==0,
                "split audio packet, leading silence and end padding");
            q.Add(2000,new byte[]{1,2,3,4});
            Check(q.Read(1500,480).All(v=>v==0) && q.Read(2000,1)[3]==4,"real silence between playback events preserved");
            var buffer=new AudioTimeline();
            buffer.Add(10,new byte[16]);buffer.Add(AudioTimeline.Rate*13,new byte[16]);
            Check(buffer.LostFrames==4,"bounded loopback buffer");
        }
    }
}
