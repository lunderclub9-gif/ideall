package com.ideal.companion

import android.app.Application
import androidx.room.Room
import com.ideal.companion.data.IdealDatabase
import com.ideal.companion.security.DatabaseKeyStore
import net.sqlcipher.database.SQLiteDatabase
import net.sqlcipher.database.SupportFactory

class IdealApp : Application() {
    lateinit var database: IdealDatabase
        private set

    override fun onCreate() {
        super.onCreate()
        SQLiteDatabase.loadLibs(this)
        val passphrase = DatabaseKeyStore(this).getOrCreatePassphrase()
        database = Room.databaseBuilder(this, IdealDatabase::class.java, "ideal.db")
            .openHelperFactory(SupportFactory(passphrase))
            .build()
    }
}
